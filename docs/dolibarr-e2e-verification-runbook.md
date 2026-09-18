# Dolibarr integration — staging end-to-end verification runbook

Companion to [issue #40](https://github.com/ademir93/nop-store/issues/40). That issue is a **manual
sign-off gate**, not an implementation task: it proves the outbound sale/compensation path against a
real Dolibarr instance, something no automated test in this repo can do (everything else is verified
against a fake transport — see `src/Tests/Nop.Tests/Nop.Plugin.Tests/Misc/DolibarrIntegration`). This
document is the checklist a human runs on staging to produce that sign-off. It does not replace #40's
acceptance criteria; it operationalizes them.

Every step below tells you: what to do, where to look, and what a pass looks like. Record the actual
outcome of each step (pass/fail + evidence) and paste the summary into #29 when done.

## 0. Prerequisites

- [ ] Staging Dolibarr instance reachable from the nopCommerce staging host, with the custom
  `nopcommerce` REST module built and **enabled**. Confirm with:
  ```
  curl -H "DOLAPIKEY: <token>" https://<dolibarr-host>/api/index.php/nopcommerce/status
  ```
  Expect `200` with the shape documented in `docs/dolibarr-side-integration-tasks.md` ("Endpoints to
  build" → `GET status`). A 404 here almost always means the module toggle is off on the Dolibarr side,
  not a routing bug — see that doc.
- [ ] The Dolibarr-side acceptance checklist in `docs/dolibarr-side-integration-tasks.md` ("Acceptance
  checklist before nopCommerce integrates against this for real") is complete. If it isn't, stop — #40
  is blocked on that, not on anything in this repo.
- [ ] Admin access to nopCommerce staging (`Admin.Plugins.Manage.Configure` on
  `Misc.DolibarrIntegration`) and to Dolibarr staging (product stock screens, stock movement log).
- [ ] Read/write access to the nopCommerce staging database, to inspect the `PendingPush` table
  directly and to force test scenarios the admin UI doesn't expose (see §1).
- [ ] Two catalogue-representative test products on staging, each mapped to a Dolibarr product via the
  `nopcommerce_external_id` extrafield (per `docs/dolibarr-side-integration-tasks.md` §`order_completed`):
  - **Product A** — single attribute, the configured size attribute only (default name `Veličina`,
    check `Misc.DolibarrIntegration.Configuration.SizeAttributeName` on staging — Admin → Configuration
    → Local plugins → Dolibarr Integration → Configure).
  - **Product B** — two attributes: size *and* a second attribute (e.g. Colour), to exercise the
    "second attribute doesn't clobber size resolution" path.
- [ ] Note the warehouse configured in `WarehouseId` on the Configure screen — stock checks below are
  against *that* nopCommerce warehouse and its mapped Dolibarr warehouse.

## 1. Speeding up staging iteration

The drain task (`drain_pending_pushes`) runs every 300s by default, and failed rows back off
exponentially (`RetryBackoffBaseSeconds` → `RetryBackoffMaxSeconds`, default 60s → 3600s,
`DolibarrIntegrationDefaults`). None of `DrainBatchSize`, `MaxAttempts`, `RetryBackoffBaseSeconds`,
`RetryBackoffMaxSeconds` are exposed on the plugin's Configure screen — they're `ISettings` values only.
Two ways to avoid waiting out a real backoff window during this verification:

- **Force a run instead of waiting**: Admin → Configuration → Scheduled Tasks → find "Push pending
  Dolibarr sales" (`drain_pending_pushes`) → **Run now**. Use this after every state change below
  instead of waiting for the 5-minute cadence.
- **Lower the backoff for the duration of this test only**: Admin → Configuration → All settings →
  search `dolibarrintegrationsettings` → set `RetryBackoffBaseSeconds` low (e.g. `10`). Revert
  afterwards — this is a staging-only convenience, not a value to leave changed.

## 2. Per-criterion verification

For each step: place/act on the order in nopCommerce staging, run the drain task (§1), then check both
sides.

### 2.1 Size-variant order decrements the correct variant

- [ ] Place and pay an order for **Product A** (qty 1, a specific size).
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

- [ ] Stop the Dolibarr staging instance (or block network access to it).
- [ ] Place and pay an order for Product A.
- [ ] Run the drain task. Expect it to fail: Status card **Pending count** stays ≥1 (row stays
  `Pending`, not `Failed`, until `MaxAttempts` is exhausted — check via
  `SELECT * FROM PendingPush WHERE OrderId = <id>` if you want to see `LastError`/`NextAttemptOnUtc`
  directly).
- [ ] Restart Dolibarr. Wait for `NextAttemptOnUtc` to elapse (or re-run §1's backoff trick), then run
  the drain task again.
- [ ] Confirm the order now shows as pushed (Pending count back to 0, Dolibarr stock decremented).
- **Pass**: no manual requeue was needed — the row retried on its own once Dolibarr came back within
  `MaxAttempts` (default 5) attempts.

### 2.4 Duplicate delivery decrements stock once

nopCommerce sends no idempotency key of its own; Dolibarr's `order_completed` handler is the
`orderid`-keyed dedupe (`already_completed` in its response — see
`docs/dolibarr-side-integration-tasks.md`). There is no admin-UI button that redelivers an
already-`Sent` row (Requeue only touches `Failed` rows), so force the replay directly:

- [ ] Complete a normal push for an order (2.1) and confirm the Dolibarr-side stock level.
- [ ] Reset that order's row(s) back to `Pending` directly in the database:
  ```sql
  UPDATE PendingPush SET StateId = 10, AttemptCount = 0, NextAttemptOnUtc = NULL,
    ClaimToken = NULL, ClaimedOnUtc = NULL WHERE OrderId = <id>;
  ```
- [ ] Run the drain task again. nopCommerce will re-send the same `orderid`/items payload.
- [ ] Confirm Dolibarr's response carries `already_completed: true` and **no second stock movement**
  was recorded — the stock level from the first push is unchanged.
- **Pass**: exactly one stock movement total across both deliveries.

### 2.5 Cancellation compensates in full

- [ ] Complete a normal push for a paid order (2.1), confirm the decrement.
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

- [ ] Complete a normal push for a multi-line paid order (at least 2 different lines/variants).
- [ ] As the customer (or via admin), submit a return request for **one line only**, then process it to
  `ItemsRefunded` status.
- [ ] Run the drain task. Confirm a `Reversal` row was queued for **only that order item**
  (`SELECT * FROM PendingPush WHERE OrderId = <id> AND MovementTypeId = 20`).
- [ ] Confirm Dolibarr's stock for the returned variant increased by the returned quantity, and the
  other line's stock is untouched.
- **Pass**: only the returned line's stock moved, by exactly the returned quantity.
- [ ] **Also verify the documented non-behaviour**: use the order's plain partial-refund action (not a
  return request) on a different order and confirm **no** reversal row is queued and Dolibarr stock is
  unaffected. If the business actually needs partial-refund-without-a-return to compensate stock, that's
  a product gap to raise against #29/#40's sign-off, not a bug to chase in this ticket.

### 2.7 Wrong API token fails clearly

- [ ] Configure screen → enter a deliberately wrong token → **Test connection**.
- [ ] Confirm the UI reports a distinct, human-readable failure (localized message for
  `AuthenticationRejected` — `Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.AuthenticationRejected`),
  not a generic error, a blank result, or a 500.
- [ ] Also verify the drain-time failure path: save the wrong token for real, push a sale, run the
  drain task, and confirm the row lands in **Recent failures** with a `LastError` that names the auth
  rejection rather than a generic "request failed" string.
- **Pass**: both the interactive Test Connection and the background drain surface a specific,
  diagnosable cause, and no order is silently dropped without a visible `LastError`.

### 2.8 Status panel accuracy

Run through this concurrently with 2.1–2.7, not as a separate pass:

- [ ] **Last successful push** updates only after a real confirmed send (not on a failed attempt).
- [ ] **Pending count** / **Failed count** track the `PendingPush` table's actual `Pending`/`Failed`
  row counts at every point above (cross-check against `SELECT StateId, COUNT(*) FROM PendingPush
  GROUP BY StateId`).
- [ ] **Recent failures** shows the order/product/attempt count/last error for 2.3's outage and 2.7's
  bad-token cases, and the **Retry** button on a row there (`RequeueFailedPushesByOrderIdAsync`)
  successfully requeues and the row clears on the next drain run.

## 3. Sign-off

When every box above is checked, post to #29:

- Go / no-go recommendation for enabling the integration in production.
- Any criterion that failed or behaved differently than expected, with the evidence (screenshot,
  `PendingPush` row, Dolibarr stock movement log entry).
- Whether the 2.6 partial-refund gap (see above) needs a product decision before go-live.
- Confirmation the Dolibarr-side acceptance checklist (`docs/dolibarr-side-integration-tasks.md`) was
  also satisfied, since #40 depends on it.

Close #40 referencing that comment once #29 has the recorded outcome.
