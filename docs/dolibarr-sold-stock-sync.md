# Next steps: sold-stock sync to Dolibarr (`sync_products` task)

Source spec (Dolibarr repo, not checked in here): sync-sold-stock-to-dolibarr instructions
provided by the user on 2026-09-13. This document translates that spec into concrete next
steps for the nopCommerce side, in `Nop.Plugin.Misc.DolibarrIntegration`.

**Status: nothing implemented yet.** `SyncProductsTask.ExecuteAsync()`
([SyncProductsTask.cs](../src/Plugins/Nop.Plugin.Misc.DolibarrIntegration/Services/SyncProductsTask.cs))
is an empty stub. The task is already registered and scheduled every 300s via
`DolibarrIntegrationDefaults.SyncProductsTask`
([DolibarrIntegrationDefaults.cs](../src/Plugins/Nop.Plugin.Misc.DolibarrIntegration/DolibarrIntegrationDefaults.cs)).
There is no settings class, no HTTP client, and no pull-side (`GET /transfers/pending`)
implementation anywhere in the plugin yet.

## Blocking dependency

The spec requires sending `dolibarr_product_id` per line, sourced from the `product_id`
field nopCommerce receives when Dolibarr pushes stock in via `GET /transfers/pending`
(api.md, Dolibarr repo). **That pull direction is not implemented in this plugin either.**
Before `sync_products` can report a real sale, something needs to persist the
nopCommerce-product → `dolibarr_product_id` mapping when stock is first pulled in. Decide
whether to build the pull side first, or stub the mapping (e.g. a generic attribute on
the product) as a placeholder — flag this to the user before starting either piece.

## Contract summary (nopCommerce side)

- nopCommerce pushes; never polls. Outbound HTTP only, same as the existing `ack` call
  direction.
- Report a line only when nopCommerce's own stock is actually decremented (payment/shipment
  event, whichever nopCommerce already uses) — not on cart add or unpaid order.
- Idempotency key is nopCommerce's own order-item id (`nop_order_item_id`), reused as-is —
  do not invent a new id.
- Endpoint: `POST /api/index.php/nopcommerce/sales` on the Dolibarr side, `DOLAPIKEY` auth,
  same as `ack`.

## Implementation checklist

1. **Settings**
   - Add a settings class (e.g. `DolibarrIntegrationSettings : ISettings`) holding the
     Dolibarr base URL, API key, and the sync watermark (timestamp or last
     `nop_order_item_id`). Persist watermark here, not on the Dolibarr side, per spec.
   - Wire into `Configure.cshtml` / `DolibarrIntegrationController` if it needs to be
     admin-editable (base URL, API key almost certainly should be).

2. **Watermark read**
   - On task start, load last watermark from settings.

3. **Query order items fulfilled since watermark**
   - Identify the nopCommerce stock-decrement event to key off (order paid / shipped —
     confirm which one actually decrements `Product.StockQuantity` in this store's
     configuration; `TrackInventory` mode and `OrderItem` fulfillment fields matter here).
   - Only include order items whose product has a known `dolibarr_product_id` mapping
     (see blocking dependency above) — skip/log the rest, don't fail the whole batch.

4. **Build batch payload**
   ```json
   { "lines": [ { "nop_order_item_id": ..., "dolibarr_product_id": ..., "qty": ..., "sold_at": "..." } ] }
   ```
   `sold_at` as ISO 8601 with offset, matching the spec's example
   (`2026-09-13T10:04:00+00:00`).

5. **POST to Dolibarr**
   - `POST {baseUrl}/api/index.php/nopcommerce/sales`, header `DOLAPIKEY: {apiKey}`,
     JSON body.
   - Use `IHttpClientFactory` (register a named/typed client in
     `NopStartup`/plugin DI registration — none exists yet).

6. **Handle response**
   - `200`: parse `high_watermark`, `lines[]` per-line results. Advance stored watermark to
     `high_watermark` **only if every line succeeded or was already-applied**. If any line
     failed, leave the watermark untouched — full retry next run.
   - Any network error / non-200: leave watermark untouched, log, return.
   - Do not throw out of `ExecuteAsync()` in a way that corrupts scheduler state — catch and
     log per nopCommerce `IScheduleTask` conventions.

7. **Logging**
   - Log batch size, applied/already_applied/failed counts, and any per-line errors via
     nopCommerce's standard logging service — needed to debug stuck watermarks in
     production.

## Testing

Per spec, the nopCommerce-side test obligation is narrower than the Dolibarr side:

- Run the task twice against a mocked failing endpoint and confirm the second run resends
  the same items (watermark did not advance past a failed batch).
- Confirm a fully-successful batch advances the watermark to `high_watermark`, not to "now".
- Confirm order items without a known `dolibarr_product_id` are excluded rather than
  causing a payload validation error.

The Dolibarr-side endpoint, `llx_nopcommerce_saleline` table, and its PHPUnit tests are out
of scope for this repo — tracked in the Dolibarr repo (`htdocs/custom/nopcommerce`).

## Open questions for the user

- Which nopCommerce event should count as "sold" in this store: order paid, or shipped?
- Build the pull side (`transfers/pending` → `dolibarr_product_id` mapping) first, or stub
  it?
- Where should Dolibarr base URL / API key live — plugin settings UI, or config/env?
