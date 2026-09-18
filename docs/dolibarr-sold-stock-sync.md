# Sold-stock sync to Dolibarr: superseded

This design note described a `sync_products` task pushing sold lines to a
`POST /api/index.php/nopcommerce/sales` endpoint, keyed by `nop_order_item_id`. That endpoint was
never built on the Dolibarr side and this note's design was never implemented.

**What replaced it:** issue #29 (and the tickets under it) shipped a different, frozen contract —
`order_completed`, which the Dolibarr module actually implements. See:

- [`docs/agents/research/dolibarr-integration-readiness-audit.md`](agents/research/dolibarr-integration-readiness-audit.md)
  for the audit that found this plugin only partially wired, and the "Divergences from the
  documented design" section for exactly how the shipped contract differs from this note's.
- The plugin source under
  [`src/Plugins/Nop.Plugin.Misc.DolibarrIntegration/`](../src/Plugins/Nop.Plugin.Misc.DolibarrIntegration/)
  for the current implementation: a durable pending-push queue
  (`Services/PendingPushService.cs`, `Data/`) drained on a schedule
  (`Services/DrainPendingPushesTask.cs`) and posted via `DolibarrHttpClient.NotifyOrderCompletedAsync`
  to `api/index.php/nopcommerce/order_completed`. Order paid, cancelled, refunded and returned
  events all feed the same queue (`Services/EventConsumer.cs`, `Services/ReversalEventConsumer.cs`).

Key differences from this note's design, for anyone who read it first:

- The identifier sent per line is the **nopCommerce** product id (resolved by Dolibarr through a
  product extrafield), not a `dolibarr_product_id` this plugin would have had to learn from a pull
  side that was never built.
- Idempotency is the ERP's, keyed on `orderid` — not a `nop_order_item_id` watermark held in plugin
  settings.
- Delivery is a durable, retried queue rather than a task advancing a single watermark.
- The pull side (`GET /transfers/pending` and everything under it) remains unimplemented and its
  schedule task is registered disabled; it is tracked as future work, not by this note.

This file is kept only as a pointer for anyone who finds it linked from an old comment or PR. It is
not maintained further.
