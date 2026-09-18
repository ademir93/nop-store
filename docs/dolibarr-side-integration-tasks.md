# Dolibarr-side tasks: nopCommerce ⇄ Dolibarr integration

**Audience:** the agent/developer working in the Dolibarr codebase for Casaba Jeans (Novi Pazar,
Serbian market — RSD, sr-Latn). This document is the handoff from the nopCommerce side
(`dolibarr-integration` branch, plugin `Nop.Plugin.Misc.DolibarrIntegration`) and lists everything
that must exist on the **Dolibarr** side for the integration to work. Full nopCommerce-side findings
are in `docs/agents/research/dolibarr-integration-readiness-audit.md` (that repo) if more detail is
ever needed — this document restates only what's relevant to the Dolibarr build.

## What this integration is

A custom Dolibarr module exposing a REST namespace at `api/index.php/nopcommerce/...` that:

1. **Receives sold-line notifications** from the webshop (nopCommerce) when an order is paid, so
   Dolibarr can decrement stock in its own system.
2. **Pushes pending stock transfers** to the webshop (e.g. new stock received, restocks) so
   nopCommerce can create/update products and adjust its own stock.
3. Exposes a **status/health endpoint** so the webshop can verify connectivity and configuration.

Nothing in stock Dolibarr provides this — the framework auto-detects
`htdocs/<module>/class/api_*.class.php` files and exposes their annotated routes, but only when the
module is built and **enabled**
([Dolibarr REST API developer wiki](https://wiki.dolibarr.org/index.php/Module_Web_Services_API_REST_(developer))).

## Current status on the nopCommerce side — read this first

The nopCommerce plugin is a **partial skeleton**, not a finished client. Concretely:

- **Only one call is live today**: `POST api/index.php/nopcommerce/order_completed`. Everything else
  below is wired in the C# client but has **no caller** — dead code, unreachable until nopCommerce-side
  work resumes.
- **The "open decision" below is resolved.** `order_completed` is the endpoint of record.
  `POST /sales` was never called from nopCommerce and its client-side C# models
  (`SalesSyncRequest`/`SalesSyncResponse` and friends) have been **deleted from the codebase** — no
  code path can call it anymore. Do not build `/sales`; see the note under "Endpoints to build"
  below.
- **The call is queued, not synchronous, and nopCommerce now retries.** Marking an order Paid no
  longer calls this endpoint directly — it writes the sold lines to a local pending-push table and
  returns immediately. A scheduled task drains that table in batches (every 5 minutes by default) and
  calls `order_completed` once per order, with all of that order's lines in one request. A failed call
  (timeout, 4xx, 5xx) leaves the order's rows queued and they are retried on every subsequent run,
  indefinitely — there is currently no attempt ceiling and no dead-letter state, so **a permanently
  rejecting response (e.g. a product Dolibarr can never resolve) will be redelivered forever** until
  someone fixes the underlying data and it succeeds. nopCommerce still sends **no idempotency key of
  its own** beyond `orderid` itself — repeated delivery of the same order is expected and normal, not
  just a failure edge case. **Build the Dolibarr endpoint idempotent and defensive regardless** — the
  module's own `orderid`-keyed idempotency (`already_completed`, see endpoint 5) is what actually
  protects against duplicate stock decrements on every one of these redeliveries.
- **One failing line now aborts the whole order's push, not just that line.** If any sold line in a
  paid order carries product attributes but none of them is the configured "size" attribute,
  nopCommerce throws before it sends anything for that order — a previously-good line in the same
  order is now withheld too, rather than shipped with the bad line silently dropped or mismatched.
  This is deliberate (nopCommerce would rather send nothing than guess at a variant), but it means an
  order can simply never arrive with no partial trace on your side. If you notice paid orders that
  never hit `order_completed`, this is the first thing to check on the nopCommerce side.
- The pull side (stock transfers, product sync) is **entirely unimplemented** on the nopCommerce
  side — the scheduled task that would call it is a no-op. You can and should build the Dolibarr
  endpoints for it now (the contract is stable and documented below), but don't expect real traffic
  against `transfers/pending` or `transfers/{id}/ack` until the nopCommerce side catches up.

None of this blocks building the Dolibarr module — it just means: build to the contract below, make
every endpoint idempotent and defensive, and don't assume the caller behaves well yet.

## Auth

Every request carries header `DOLAPIKEY: <token>`. This is standard Dolibarr REST auth — matched
against `llx_user.api_key`, 401 on missing/invalid
([api_access.class.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/api/class/api_access.class.php)).
No changes needed here; just make sure the API user backing the integration's key has exactly the
permissions it needs (product read/write, stock movement write) and nothing more — the nopCommerce
admin config page stores this token in plaintext and renders it back into an admin page (matches
nopCommerce house style, but treat the Dolibarr-side user as sensitive).

**Require HTTPS** for this endpoint in production — the nopCommerce client does not enforce a scheme
and would happily send the token over plaintext HTTP if misconfigured.

## Endpoints to build

All paths relative to `api/index.php/nopcommerce/`.

### 1. `GET status`

Health/config check. Not yet called by nopCommerce, but cheap and useful — build it, and it's the
natural target for a future "Test connection" button on the nopCommerce admin page.

Response:

```json
{
  "status": "ok",
  "dolibarr_version": "string",
  "module_version": "string",
  "server_time": "<see Dates note below>",
  "webshop_warehouse_id": 12,
  "pending_transfers": 3
}
```

### 2. `GET transfers/pending?limit=&warehouse_id=&include_failed=`

Returns stock transfers Dolibarr wants pushed to the webshop (new stock, restocks). Not yet called by
nopCommerce (pull side unimplemented there) — build to spec, traffic comes later.

Response:

```json
{
  "server_time": "<see Dates note>",
  "webshop_warehouse_id": 12,
  "count": 2,
  "transfers": [ /* Transfer objects, see below */ ]
}
```

### 3. `GET transfers/{id}`

Same `Transfer` shape as one entry of `transfers[]` above, fetched individually.

**`Transfer` object:**

```json
{
  "transfer_id": 501,
  "ref": "TR2026-0042",
  "label": "string",
  "status": 1,
  "origin": "string",
  "stock_already_moved": true,
  "sync_flag": false,
  "sync_attempts": 0,
  "pull_token": "opaque-string-used-for-ack",
  "source_warehouse": { "id": 3, "ref": "WH-MAIN", "label": "Main warehouse" },
  "webshop_warehouse": { "id": 12, "ref": "WH-WEB", "label": "Webshop warehouse" },
  "date_creation": "<see Dates note>",
  "lines": [ /* TransferLine objects */ ]
}
```

**`TransferLine` object** — this is the payload that lets nopCommerce create/update a product, so
get it right:

```json
{
  "line_id": 9001,
  "product_id": 4455,
  "ref": "JNS-501-BLU",
  "label": "string",
  "description": "string",
  "barcode": "string",
  "price": 1999.00,
  "price_ttc": 2398.80,
  "tva_tx": 20.0,
  "weight": 0.6,
  "weight_units": 99,
  "is_variant": true,
  "parent": { "product_id": 4400, "ref": "JNS-501", "label": "string" },
  "attributes": [
    {
      "attribute_id": 1,
      "attribute_ref": "SIZE",
      "attribute_label": "Size",
      "value_id": 12,
      "value_ref": "M",
      "value_label": "Medium"
    },
    {
      "attribute_id": 2,
      "attribute_ref": "COLOR",
      "attribute_label": "Colour",
      "value_id": 30,
      "value_ref": "BLU",
      "value_label": "Blue"
    }
  ],
  "qty": 24,
  "batch": "string-or-null",
  "stock_in_webshop_warehouse": 24,
  "stock_in_source_warehouse": 176,
  "nop_product_id": null,
  "nop_combination_id": null,
  "sync_flag": false
}
```

Notes for the Dolibarr side:

- `weight_units`: nopCommerce's weight-conversion code treats `99` as "pounds, not metric" but has a
  bug where it doesn't actually convert — if you send pound-denominated weights with `weight_units:
  99` today, nopCommerce will store the pound number as if it were kilograms. **Until the nopCommerce
  side fixes this, send weight already normalized to kilograms** (or flag it back to nopCommerce as a
  blocking bug rather than relying on `weight_units`).
- `attributes` is a **list on purpose** — send every attribute (Size *and* Colour, etc.), not just
  one. A known nopCommerce-side bug currently only reads the first entry; that's their bug to fix, but
  don't let it shape what you send — send the complete set so the fix is a no-op on your side once
  applied.
- `nop_product_id` / `nop_combination_id` start `null`. They only get populated once nopCommerce
  round-trips a value through the `ack` call below — this is **the** mechanism by which Dolibarr
  learns "this Dolibarr product id maps to that nopCommerce product id." Persist that mapping when you
  receive it (see endpoint 4).
- `ref` on a variant line is the natural join key nopCommerce will store as the product/combination
  SKU — keep it stable and unique.

### 4. `POST transfers/{id}/ack`

nopCommerce calls this after it has applied (or failed to apply) a transfer, to confirm and to hand
back the id mapping.

Request:

```json
{
  "pull_token": "opaque-string-from-the-transfer",
  "success": true,
  "error": null,
  "lines": [
    {
      "line_id": 9001,
      "success": true,
      "nop_product_id": 778,
      "nop_combination_id": 55,
      "error": ""
    }
  ]
}
```

Response:

```json
{
  "transfer_id": 501,
  "ref": "TR2026-0042",
  "status": 2,
  "sync_flag": true,
  "already_synced": false,
  "message": "string"
}
```

**This is the endpoint that closes the loop for B5 on the nopCommerce side** (the outbound sale
payload otherwise can't identify a Dolibarr product). Persist `nop_product_id` /
`nop_combination_id` per `product_id` from this call — every future `order_completed`/`sales` payload
from nopCommerce for that product needs to resolve back to your Dolibarr `product_id`/variant via
this mapping (see "Reverse mapping" note under endpoint 5/6).

Validate `pull_token` against the transfer you issued it for; reject/ignore if it doesn't match or
the transfer was already acknowledged (`already_synced: true` should be a safe no-op response, not an
error) — nopCommerce may retry this call.

### 5. `POST order_completed` — the endpoint currently receiving live traffic, and the endpoint of record

Request body is an **object**, not the bare array earlier drafts of this doc described — nopCommerce
was sending a bare array against this contract for a while, which this module correctly rejects with
400 before reading anything; that bug is now fixed on the nopCommerce side:

```json
{
  "orderid": 10234,
  "items": [
    { "productid": 778, "attribute": "Veličina", "attributeValue": "M", "quantity": 1 }
  ]
}
```

- `productid` is the **nopCommerce** product id. This is intentional, not a defect to fix later —
  resolve it through the product extrafield `nopcommerce_external_id`, as this module already does.
  There is no separate Dolibarr-id payload to switch to; `order_completed` is the only contract
  nopCommerce will ever send, so build the extrafield resolution as the permanent path, not a
  stopgap. (The `ack` mapping from endpoint 4 is unrelated to this — it exists for the pull side, not
  for resolving `order_completed` traffic. Don't treat it as a prerequisite for this endpoint.)
- `attribute`/`attributeValue` is a **single pair, by design** — this module matches a variant by
  `attributeValue` alone, using `attribute` only to disambiguate, and the Casaba Jeans catalogue only
  needs the size attribute (Veličina on both sides) to identify a line. nopCommerce sends exactly one
  configured attribute (defaults to the name "Veličina", operator-configurable) and ignores any others
  on the line — this replaces an earlier nopCommerce bug where it sent whichever attribute happened to
  parse first. If a line carries attributes but none matches the configured name, nopCommerce now
  throws on its side rather than sending a guessed pair — see the note above about one bad line
  aborting the whole order.
- **A line with no attributes at all omits both `attribute` and `attributeValue`** (the keys are
  absent, not present-and-empty) — resolve the product directly by `productid` in that case.
- **The response body is read and matters** — nopCommerce deserializes it and branches on
  `already_completed`. Return real JSON on every 2xx response:

  ```json
  {
    "already_completed": false,
    "items": [
      { "fk_product": 778, "stock_movement_id": 9001, "stock_reel": 23.0 }
    ]
  }
  ```

  - `already_completed: true` on a replay of an `orderid` you've already recorded — return it with no
    stock movement, and nopCommerce treats that as a legitimate, non-error outcome.
  - `fk_product`, `stock_movement_id` and `stock_reel` (remaining stock in the webshop warehouse)
    per item, in the same order as the request's `items`, are read but not currently acted on beyond
    that — keep them accurate anyway, since nopCommerce-side consumers of this data are expected.
  - A 400 (bad body), 404 and 409 are each surfaced as a distinct exception type on the nopCommerce
    side (informational for now — none of the three currently trigger a retry).
- **Idempotency is your job, keyed on `orderid`**, exactly as described above — nopCommerce still
  sends no idempotency key of its own and can redeliver the same `orderid`. `already_completed` in
  your response is what protects against a double decrement; don't rely on nopCommerce to dedupe.

There is no `/sales` endpoint to build. An earlier version of this document described a competing
`POST /sales` contract (envelope body, `nop_order_item_id` idempotency key, `high_watermark` batching)
as the safer long-term choice and recommended building it. That contract's nopCommerce-side client
code has since been deleted outright — nothing in the nopCommerce codebase can call it, so building it
would be wasted effort. `order_completed` above is the endpoint of record.

## Dates

Type the timestamp fields carefully — `server_time`, `date_creation`, `sold_at`. nopCommerce's C#
client currently expects some of these as native date/time and would fail to parse a raw Unix
timestamp. **Agree explicitly and send ISO-8601 with a numeric offset** (e.g.
`2026-09-13T10:04:00+00:00`) for every timestamp field in every response — that's the format already
pinned for `sold_at` and the safest choice across the board.

## Internal Dolibarr operations you'll likely build on top of

- **Stock decrement**: `POST /stockmovements` — mandatory `product_id`, `warehouse_id`, `qty`
  (negative to decrease), optional `type`, `batch`, `movementcode`, `label`, `price`, `datem`
  ([api_stockmovements.class.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/product/stock/class/api_stockmovements.class.php)).
  This is what your `order_completed`/`sales` handler should call per line once resolved to a
  Dolibarr product id and warehouse.
- **Creating a sales order upstream is optional** for this integration — the whole point of the
  custom single-shot `order_completed`/`sales` endpoint is to avoid Dolibarr's native three-step
  `POST /orders` → `POST /orders/{id}/lines` → `POST /orders/{id}/validate` flow
  ([api_orders.class.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/commande/class/api_orders.class.php)).
  Only go that route if the business actually wants a Dolibarr sales order record per nopCommerce
  order, not just a stock decrement.

## Build mechanics

- New module under `htdocs/<module>/class/api_nopcommerce.class.php`, class `extends DolibarrApi`,
  routes declared via Restler docblock annotations (`/** @url GET nopcommerce/status */` etc. — see
  the [modulebuilder template](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/modulebuilder/template/class/api_mymodule.class.php)
  and [Restler annotation reference](https://github.com/Luracast/Restler/blob/master/ANNOTATIONS.md)).
- The module must be **enabled** in Dolibarr — an unavailable/404 route from a route that "should"
  exist almost always means the module toggle is off, not a routing bug.
- Persist at minimum: the `nop_product_id`/`nop_combination_id` ↔ Dolibarr product/variant mapping
  table (populated by `ack`), and an applied-lines/idempotency table for whichever of `sales` /
  `order_completed` you're accepting live traffic on.

## Acceptance checklist before nopCommerce integrates against this for real

1. `curl -H "DOLAPIKEY: …" https://<host>/api/index.php/nopcommerce/status` returns 200 with the
   shape above.
2. `ack` persists the id mapping and is idempotent on replay (`already_synced: true`, no side
   effects).
3. `order_completed` and/or `sales` tolerate exact-duplicate requests without double-decrementing
   stock.
4. A multi-attribute variant (Size **and** Colour) round-trips through `transfers/pending` → `ack`
   without losing either attribute.
5. All timestamp fields are agreed as ISO-8601 with offset and verified against nopCommerce's actual
   deserializer, not just against this spec.
6. Confirm with the nopCommerce side which of `order_completed` / `sales` is the endpoint of record
   going forward, and get the loser removed from the nopCommerce codebase rather than left live.

## Open questions to send back to the nopCommerce side

- Confirm `sales` vs `order_completed` as the long-term contract (see "Open decision" above).
- Confirm the trigger event: nopCommerce currently reports on **order paid**, but decrements its own
  stock at **order placement** — meaning COD/bank-transfer orders that are placed but never paid
  already reduced nopCommerce's stock without ever being reported to Dolibarr, and there's no
  compensating message on cancel/refund/return. Decide whether Dolibarr needs to also handle
  compensating (positive) stock movements for those cases, or whether nopCommerce should change its
  trigger.
- Confirm the warehouse: nopCommerce's config only holds one `WarehouseId` — confirm this matches
  `webshop_warehouse_id` from `status`/`transfers/pending`.
