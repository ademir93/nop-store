# Dolibarr integration — production end-to-end verification runbook

Companion to [issue #40](https://github.com/ademir93/nop-store/issues/40). That issue is a **manual
sign-off gate**, not an implementation task: it proves the outbound sale/compensation path against the
real Dolibarr instance, something no automated test in this repo can do (everything else is verified
against a fake transport — see `src/Tests/Nop.Tests/Nop.Plugin.Tests/Misc/DolibarrIntegration`). This
document is the checklist a human runs to produce that sign-off. It does not replace #40's acceptance
criteria; it operationalizes them.

**Environment.** There is no staging copy anymore. This runbook runs against production:

- Webshop: `https://csbjeans.com`
- Dolibarr: `https://erp.csbjeans.com`

The first revision of this document (commit `a1621e9`) assumed a staging instance. Steps that were
harmless there — stopping Dolibarr, saving a wrong token, lowering the retry backoff — would disturb real
orders on production, so this revision replaces them with lower-impact equivalents. Follow this revision
for live runs.

Every step below tells you: what to do, where to look, and what a pass looks like. Record the actual
outcome of each step (pass/fail + evidence) and paste the summary into #29 when done.

## Live-run safety rules

Read these before touching anything.

1. **Real orders share the queue.** Any real customer order paid during the run goes through the same
   `PendingPush` table and drain task as your test orders. Never edit, reset, or requeue rows that are
   not yours: every SQL statement below filters by your test `OrderId`, and every one should be preceded
   by a `SELECT` with the same `WHERE` clause.
2. **`Enabled` decides what gets queued.** `EventConsumer` queues a sale only while the integration is
   enabled and configured (`Enabled`, `Url` and `Token` all set). Orders paid while it is off are never
   queued and are not backfilled later. Note the current state on the Configure screen before you start.
   If it is off, switching it on for this run means real orders start pushing too — that is the intended
   production behaviour, but only do it once you have checked that the products you expect to sell are
   mapped in Dolibarr. A line Dolibarr cannot resolve lands in **Recent failures**.
3. **Test data only.** Use a dedicated test customer and the two test products from §0, quantity 1.
   Pay with an offline payment method and use **Mark as paid** on the order, or make a small real
   payment you refund afterwards. When refunding, use the **(offline)** refund actions so no payment
   gateway call is made.
4. **Pick a quiet window.** Plan one to two hours. Tell whoever uses the ERP that stock movements for
   the test products will appear.
5. **Do not stop the live ERP, do not lower the global retry backoff.** §2.3 and §2.7 give the
   replacements. Do not leave any plugin setting changed at the end of the run.
6. **Record a baseline first.** Write down Dolibarr's stock for every variant of Products A and B, the
   Status card's Pending/Failed counts, and the current value of every setting you will change
   (`Enabled`, `Url`, `Token`, and the state of the "Push pending Dolibarr sales" scheduled task).
7. **Rotate the API key afterwards** if it was shared outside a password manager while preparing (chat,
   tickets, shell history). Regenerate it in Dolibarr, paste it into the Token field, save, and press
   **Test connection**.

## 0. Prerequisites

- [ ] Dolibarr is reachable from the nopCommerce host with the custom `nopcommerce` REST module built
  and **enabled**. Confirm with:
  ```
  curl -H "DOLAPIKEY: <token>" https://erp.csbjeans.com/api/index.php/nopcommerce/status
  ```
  Expect `200` with the shape documented in `docs/dolibarr-side-integration-tasks.md` ("Endpoints to
  build" → `GET status`). A 404 here almost always means the module toggle is off on the Dolibarr side,
  not a routing bug — see that doc. A `401` without a token says nothing about the module: Dolibarr
  checks auth before routing.
  _Confirmed 2026-09-20: `status: "ok"`, Dolibarr 23.0.3, module 1.0, `webshop_warehouse_id: 4`._
- [ ] The plugin `Url` setting is `https://erp.csbjeans.com` — the host root only. The plugin appends
  `api/index.php/nopcommerce/...` itself (`DolibarrIntegrationDefaults`).
- [ ] The Dolibarr-side acceptance checklist in `docs/dolibarr-side-integration-tasks.md` ("Acceptance
  checklist before nopCommerce integrates against this for real") is complete. If it isn't, stop — #40
  is blocked on that, not on anything in this repo.
- [ ] Admin access to nopCommerce (`Admin.Plugins.Manage.Configure` on `Misc.DolibarrIntegration`) and to
  Dolibarr (product stock screens, stock movement log).
- [ ] Read access to the nopCommerce database, and write access limited to the single reset in §2.4 and
  the optional backoff clear in §1. Take a database backup before the run.
- [ ] Two catalogue-representative test products, each mapped to a Dolibarr product via the
  `nopcommerce_external_id` extrafield (per `docs/dolibarr-side-integration-tasks.md` §`order_completed`):
  - **Product A** — single attribute, the configured size attribute only (default name `Veličina`,
    check `Misc.DolibarrIntegration.Configuration.SizeAttributeName` — Admin → Configuration → Local
    plugins → Dolibarr Integration → Configure).
  - **Product B** — two attributes: size *and* a second attribute (e.g. Colour), to exercise the
    "second attribute doesn't clobber size resolution" path.
- [ ] Note the nopCommerce warehouse configured in `WarehouseId` on the Configure screen. It is a
  nopCommerce warehouse id and will not equal Dolibarr's `webshop_warehouse_id` (4); stock checks below
  are against that warehouse pair.
- [ ] `pending_transfers` in the status response counts stock Dolibarr wants pushed *to* the webshop.
  nopCommerce does not consume that pull side yet, so a non-zero value is expected and not part of #40.

## 1. Speeding up iteration on live

The drain task (`drain_pending_pushes`) runs every 300s by default, and failed rows back off
exponentially (`RetryBackoffBaseSeconds` → `RetryBackoffMaxSeconds`, default 60s → 3600s,
`DolibarrIntegrationDefaults`). None of `DrainBatchSize`, `MaxAttempts`, `RetryBackoffBaseSeconds`,
`RetryBackoffMaxSeconds` are exposed on the Configure screen — they are `ISettings` values only.

- **Force a run instead of waiting**: Admin → Configuration → Scheduled Tasks → find "Push pending
  Dolibarr sales" (`drain_pending_pushes`) → **Run now**. Use this after every state change below
  instead of waiting for the 5-minute cadence.
- **Do not lower `RetryBackoffBaseSeconds` on production.** It is a global setting and would change how
  real failing orders retry. To skip a backoff wait for your own test order only, clear that one row's
  wait (a row with `NextAttemptOnUtc = NULL` is eligible on the next run):
  ```sql
  SELECT * FROM PendingPush WHERE OrderId = <test order id>;
  UPDATE PendingPush SET NextAttemptOnUtc = NULL WHERE OrderId = <test order id>;
  ```
  Otherwise just wait out the window (about 60s after the first failure by default) and press **Run now**.

## 2. Per-criterion verification

For each step: place/act on the order on the webshop, run the drain task (§1), then check both sides.

### 2.1 Size-variant order decrements the correct variant

- [ ] Place and pay a test order for **Product A** (qty 1, a specific size).
- [ ] Run the drain task. Configure screen → Status card → **Last successful push** should update;
  **Pending count** for this order should drop to 0.
- [ ] On Dolibarr, confirm the stock movement (`/stockmovements` or the product's stock tab) decremented
  the exact size variant sold, not the parent product or a different size.
- **Pass**: exactly one stock movement, correct variant, correct quantity.

### 2.2 Second attribute doesn't break size resolution

- [ ] Repeat 2.1 with **Product B** (size *and* colour set on the line).
- [ ] Confirm Dolibarr decremented the line identified by the **size** value, using the configured size
  attribute name to disambiguate (`docs/dolibarr-side-integration-tasks.md`, `order_completed` notes) —
  not a wrong variant, and not a request Dolibarr rejected for an unresolvable attribute pair.
- **Pass**: same as 2.1, using Product B.

### 2.3 Outage doesn't lose the sale

Do not stop the production ERP. Simulate the outage from the webshop side instead, and stop real orders
from being drained against the broken setting:

- [ ] Run the drain task until **Pending count** is 0 (real rows drained), so only your test row is
  affected.
- [ ] Admin → Configuration → Scheduled Tasks → untick **Enabled** on "Push pending Dolibarr sales" and
  save. nopCommerce's **Run now** bypasses the Enabled flag; if it does not on your version, skip this
  step and keep the whole outage window under 5 minutes.
- [ ] Configure screen → set `Url` to `https://dolibarr-outage-test.invalid` (an `.invalid` host fails
  DNS immediately) → save.
- [ ] Place and pay a test order for Product A.
- [ ] Run the drain task. Expect it to fail: Status card **Pending count** stays ≥1 (row stays
  `Pending`, not `Failed`, until `MaxAttempts` is exhausted — check via
  `SELECT * FROM PendingPush WHERE OrderId = <id>` if you want to see `LastError`/`NextAttemptOnUtc`
  directly). Any real order paid inside this window is still `Pending` and untouched apart from that one
  attempt.
- [ ] Restore `Url` to `https://erp.csbjeans.com`, save, press **Test connection**, then re-enable the
  scheduled task.
- [ ] Wait for `NextAttemptOnUtc` to elapse (or clear it for your test order, §1), then run the drain
  task again.
- [ ] Confirm the test order now shows as pushed (Pending count back to baseline, Dolibarr stock
  decremented) and the Failed count is unchanged from baseline.
- **Pass**: no manual requeue was needed — the row retried on its own once the URL was restored within
  `MaxAttempts` (default 5) attempts.

### 2.4 Duplicate delivery decrements stock once

nopCommerce sends no idempotency key of its own; Dolibarr's `order_completed` handler is the
`orderid`-keyed dedupe (`already_completed` in its response — see
`docs/dolibarr-side-integration-tasks.md`). There is no admin-UI button that redelivers an
already-`Sent` row (Requeue only touches `Failed` rows), so force the replay directly, on your test
order only:

- [ ] Complete a normal push for a test order (2.1) and confirm the Dolibarr-side stock level.
- [ ] Look at the rows first, then reset that order's row(s) back to `Pending`, inside a transaction, and
  check the affected-row count matches what you saw before committing:
  ```sql
  SELECT * FROM PendingPush WHERE OrderId = <test order id>;

  BEGIN TRANSACTION;
  UPDATE PendingPush SET StateId = 10, AttemptCount = 0, NextAttemptOnUtc = NULL,
    ClaimToken = NULL, ClaimedOnUtc = NULL WHERE OrderId = <test order id>;
  -- expect: the same number of rows the SELECT returned
  COMMIT;
  ```
- [ ] Run the drain task again. nopCommerce will re-send the same `orderid`/items payload.
- [ ] Confirm Dolibarr's response carries `already_completed: true` and **no second stock movement**
  was recorded — the stock level from the first push is unchanged.
- **Pass**: exactly one stock movement total across both deliveries.

### 2.5 Cancellation compensates in full

- [ ] Complete a normal push for a paid test order (2.1), confirm the decrement.
- [ ] Cancel the order in nopCommerce admin (order must still be `Paid` when cancelled — this is what
  `ReversalEventConsumer.HandleEventAsync(OrderStatusChangedEvent)` keys on).
- [ ] Run the drain task. Confirm a `Reversal` row was queued and sent
  (`order_reversal`/compensating movement, per `docs/dolibarr-side-integration-tasks.md`).
- [ ] Confirm Dolibarr's stock for that variant returned to its pre-sale level.
- **Pass**: stock back to exactly the pre-sale quantity, one compensating movement.

### 2.6 Partial refund compensates only the refunded lines

**Read this before testing** — the acceptance criterion's wording ("a partial refund") maps to a
specific nopCommerce flow, not the generic order Refund action:

- A **full refund** (`OrderRefundedEvent` where `RefundedAmount >= OrderTotal`) *is* treated as a whole-
  order reversal, same as a cancellation.
- A **partial refund via the order's plain "Refund"/"Partially refund" admin action is deliberately not
  compensated** — nopCommerce core only tracks a refund as a total amount (`Order.RefundedAmount`),
  with no per-line quantity to attribute it to, and `ReversalEventConsumer` does not invent one (see the
  type-level remarks in `Services/ReversalEventConsumer.cs`).
- **Per-line compensation is handled through Return Requests instead**: a `ReturnRequest` reaching
  `ItemsRefunded` status queues a reversal for exactly that order item and quantity.

So test it as a return, not a refund:

- [ ] Complete a normal push for a multi-line paid test order (at least 2 different lines/variants).
- [ ] As the test customer (or via admin), submit a return request for **one line only**, then process
  it to `ItemsRefunded` status.
- [ ] Run the drain task. Confirm a `Reversal` row was queued for **only that order item**
  (`SELECT * FROM PendingPush WHERE OrderId = <id> AND MovementTypeId = 20`).
- [ ] Confirm Dolibarr's stock for the returned variant increased by the returned quantity, and the
  other line's stock is untouched.
- **Pass**: only the returned line's stock moved, by exactly the returned quantity.
- [ ] **Also verify the documented non-behaviour**: on a different test order, use the order's partial
  refund action (the **(offline)** variant, not a return request) and confirm **no** reversal row is
  queued and Dolibarr stock is unaffected. If the business actually needs partial-refund-without-a-return
  to compensate stock, that's a product gap to raise against #29/#40's sign-off, not a bug to chase in
  this ticket.

### 2.7 Wrong API token fails clearly

Two parts. The first is safe on production; the second is optional and needs a quiet window.

- [ ] **Interactive check (safe).** Configure screen → enter a deliberately wrong token → **Test
  connection**. This tests the values in the form only; it does not save the settings or send a sale.
- [ ] Confirm the UI reports a distinct, human-readable failure (localized message for
  `AuthenticationRejected` — `Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.AuthenticationRejected`),
  not a generic error, a blank result, or a 500. Then reload the page without saving so the real token
  stays in place.
- [ ] **Drain-time check (optional, quiet window only).** Run the drain task until **Pending count** is
  0, disable the scheduled task as in §2.3, save the wrong token for real, place and pay a test order,
  run the drain task, and confirm the row lands in **Recent failures** with a `LastError` that names the
  auth rejection rather than a generic "request failed" string. Then restore the real token, save,
  **Test connection**, re-enable the scheduled task, and use **Retry** on your test row. If you skip this
  part, record criterion 7 as only partially verified on production.
- **Pass**: the interactive Test Connection surfaces a specific, diagnosable cause; and, if run, so does
  the background drain, with no order silently dropped without a visible `LastError`.

### 2.8 Status panel accuracy

Run through this concurrently with 2.1–2.7, not as a separate pass:

- [ ] **Last successful push** updates only after a real confirmed send (not on a failed attempt).
- [ ] **Pending count** / **Failed count** track the `PendingPush` table's actual `Pending`/`Failed`
  row counts at every point above (cross-check against `SELECT StateId, COUNT(*) FROM PendingPush
  GROUP BY StateId`). On production these include real orders, so compare against your baseline rather
  than expecting zero.
- [ ] **Recent failures** shows the order/product/attempt count/last error for 2.7's bad-token case (and
  2.3's outage if a row ever reached `Failed`), and the **Retry** button on a row there
  (`RequeueFailedPushesByOrderIdAsync`) successfully requeues and the row clears on the next drain run.
  Use Retry on your own test rows only.

## 3. Sign-off

Before writing the result, restore and clean up:

- [ ] `Url` is `https://erp.csbjeans.com`, `Token` is the real token, and **Test connection** succeeds.
- [ ] The "Push pending Dolibarr sales" scheduled task is enabled again.
- [ ] `Enabled` is in the state you decided on, and matches what you write below.
- [ ] Test orders are cancelled or refunded and Dolibarr stock for Products A and B matches the baseline
  you recorded (correct it in Dolibarr if a step left it off). Leave the test `PendingPush` rows in
  place as an audit trail.
- [ ] Failed count equals its baseline.

When every box above is checked, post to #29:

- Go / no-go recommendation for enabling the integration in production. If `Enabled` was already on
  before this run, phrase it as keep enabled / switch off.
- Any criterion that failed or behaved differently than expected, with the evidence (screenshot,
  `PendingPush` row, Dolibarr stock movement log entry), and anything you skipped and why (for example
  the optional drain-time check in 2.7).
- Whether the 2.6 partial-refund gap (see above) needs a product decision before go-live.
- Confirmation the Dolibarr-side acceptance checklist (`docs/dolibarr-side-integration-tasks.md`) was
  also satisfied, since #40 depends on it.

Close #40 referencing that comment once #29 has the recorded outcome.
