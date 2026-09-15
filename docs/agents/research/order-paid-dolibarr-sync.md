# Research: catching "order paid" in nopCommerce and pushing the order to Dolibarr

## Summary of recommended approach

- **Subscribe to `OrderPaidEvent`** (`Nop.Core.Domain.Orders.OrderPaidEvent`) via a new `IConsumer<OrderPaidEvent>` class in the plugin. It is the single canonical "order became Paid" signal, published by `OrderProcessingService.ProcessOrderPaidAsync`, the one method reached by every paid-transition path (checkout, capture, recurring, manual mark-as-paid). Do **not** hook `OrderUpdatedEvent` + check `PaymentStatus`.
- Consumers are **auto-discovered by reflection** at startup — no manual DI, no `plugin.json` change.
- From the consumer, call the existing `DolibarrHttpClient` and POST to the custom Dolibarr endpoint, reusing the plugin's conventions (`DOLAPIKEY` header, base-URL-from-settings, Newtonsoft JSON, `[JsonProperty("snake_case")]` DTOs under `Domain/Api/`).
- **Design-critical caveat:** `EventPublisher.PublishAsync` swallows and logs consumer exceptions (`src/Libraries/Nop.Services/Events/EventPublisher.cs:34-49`), so a failed push is silently lost and not retried by the event system.

## Question 1 — Catching "order paid"

**1a. Event + publish site**
- `OrderPaidEvent`, namespace `Nop.Core.Domain.Orders`; ctor `OrderPaidEvent(Order order)`, exposes `Order` — `src/Libraries/Nop.Core/Domain/Orders/OrderPaidEvent.cs:6-21`.
- Published in `ProcessOrderPaidAsync`: `await _eventPublisher.PublishAsync(new OrderPaidEvent(order));` — `src/Libraries/Nop.Services/Orders/OrderProcessingService.cs:1097`.
- `ProcessOrderPaidAsync` is the shared choke point, called (each guarded by `PaymentStatus == Paid`) from: `PlaceOrderAsync` (`OrderProcessingService.cs:1596`), recurring payment (`:1966`), `CaptureAsync` (`:2467`), `MarkOrderAsPaidAsync` (`:2539`).

**1b. Does MarkOrderAsPaid publish it? Yes, indirectly**
- `MarkOrderAsPaidAsync` sets `PaymentStatusId = (int)PaymentStatus.Paid`, saves, runs `CheckOrderStatusAsync`, then calls `ProcessOrderPaidAsync` → publishes the event — `OrderProcessingService.cs:2522-2540`. One `OrderPaidEvent` subscription catches all four paths.

**1c. IConsumer<T> pattern**
- Interface `Nop.Services.Events.IConsumer<T>` with `Task HandleEventAsync(T eventMessage)` — `src/Libraries/Nop.Services/Events/IConsumer.cs:7-14`.
- Auto-registration via reflection: `typeFinder.FindClassesOfType(typeof(IConsumer<>))` then `services.AddScoped(...)` — `src/Presentation/Nop.Web.Framework/Infrastructure/NopStartup.cs:311-318` (official docs confirm: consumers found/registered "using reflection", https://docs.nopcommerce.com/en/developer/tutorials/events.html).
- Dispatch swallows+logs consumer exceptions — `src/Libraries/Nop.Services/Events/EventPublisher.cs:20-49`.
- **In-repo examples:** Brevo `EventConsumer : ... IConsumer<OrderPaidEvent>` with `HandleEventAsync(OrderPaidEvent)` acting on `eventMessage.Order` — `src/Plugins/Nop.Plugin.Misc.Brevo/Services/EventConsumer.cs:14-23,123-131`. Intesa `OrderStatusEventConsumer : IConsumer<OrderStatusChangedEvent>` under `Infrastructure/`, whose comment states no manual DI needed — `src/Plugins/Nop.Plugin.Payments.Intesa/Infrastructure/OrderStatusEventConsumer.cs:26-30`.
- **Class location:** anywhere in the plugin assembly; in-repo convention is `Infrastructure/` or `Services/`. `Infrastructure/` matches this plugin's `NopStartup.cs` placement.

## Question 2 — Sending the order to Dolibarr's HTTP API

**2a. Existing plugin conventions (reuse verbatim)**
- Typed client registered `services.AddHttpClient<DolibarrHttpClient>().WithProxy();` — `src/Plugins/Nop.Plugin.Misc.DolibarrIntegration/Infrastructure/NopStartup.cs:22`.
- Constructor sets base URL (trailing slash enforced), `Accept: application/json`, and `DOLAPIKEY` header from token — `Services/DolibarrHttpClient.cs:24-35`; header name via `DolibarrIntegrationDefaults.ApiKeyHeader` = `"DOLAPIKEY"` (`DolibarrIntegrationDefaults.cs:22`); URL/token from `DolibarrIntegrationSettings.Url/.Token` (`DolibarrIntegrationSettings.cs:13-18`).
- POST pattern to copy (`AckTransferAsync`): Newtonsoft serialize → UTF-8 `StringContent` `application/json` → `PostAsync(path, content)` → `EnsureSuccessStatusCode()` → deserialize — `Services/DolibarrHttpClient.cs:100-110`.
- Endpoint paths are relative constants under the custom namespace `api/index.php/nopcommerce/...` — `DolibarrIntegrationDefaults.cs:27-44`.
- DTO convention: `Domain/Api/<Area>/` classes with `[JsonProperty("snake_case")]` (e.g. `Domain/Api/Sales/SalesSyncRequest.cs:8-15`, `Domain/Api/Transfers/TransferAckRequest.cs`). Note a `Domain/Api/Sales/` payload already exists (`POST api/index.php/nopcommerce/sales`, sold-lines keyed by `nop_order_item_id`) — confirm reuse vs new whole-order DTO.

**2b. Dolibarr built-in REST reference (primary sources)**
- Auth = `DOLAPIKEY` header (per-user "Key for API"); Dolibarr reads `HTTP_DOLAPIKEY` (or discouraged `api_key` query param) matched against `llx_user.api_key` — [api_access.class.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/api/class/api_access.class.php), [api/index.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/api/index.php), [wiki](https://wiki.dolibarr.org/index.php/Module_Web_Services_API_REST_(developer)).
- Base URL `http://<server>/api/index.php/<resource>`, GET/POST/PUT/DELETE (wiki).
- Built-in `/orders` is **two-step**: (1) `POST /orders` — mandatory `socid`+`date`, plus `type`, `lines[]` of `{fk_product, qty}`, `note_private`; returns order id; (2) `POST /orders/{id}/lines` — `fk_product`, `qty`, `subprice`, `tva_tx`, `desc`, `label`; (3) `POST /orders/{id}/validate` — optional `{idwarehouse, notrigger}`. Source: [api_orders.class.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/commande/class/api_orders.class.php). This multi-step friction is why a custom single-shot endpoint is preferable.

**2c. Custom Dolibarr endpoint (user builds it)**
- File `htdocs/<module>/class/api_<name>.class.php`; framework auto-detects; owning module must be enabled — [wiki](https://wiki.dolibarr.org/index.php/Module_Web_Services_API_REST_(developer)).
- Class `extends DolibarrApi`; routes via Restler docblock annotations, e.g. `/** @url POST myobjects/ */ public function post($request_data=null)`, `/** @url GET myobjects/{id} */` — [template api_mymodule.class.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/modulebuilder/template/class/api_mymodule.class.php); [Restler annotations](https://github.com/Luracast/Restler/blob/master/ANNOTATIONS.md).
- Implication: the JSON body/path is defined by the user's PHP class, so the C# DTO is a contract to agree with the Dolibarr module. Mirror built-in order fields (`socid`, `fk_product`, `qty`, `subprice`) to ease forwarding. The Dolibarr module is out of scope for this repo (`docs/dolibarr-sold-stock-sync.md:91-92`).

## Recommended implementation sketch (no code changes)

1. New DTOs under `Domain/Api/Orders/`: `OrderSyncRequest` (order id/number, `socid`/customer ref, currency, totals, timestamp, `lines[]`) and `OrderSyncResponse` (`dolibarr_order_id`, `status`, `error`), `[JsonProperty("snake_case")]`. Confirm reuse of existing `SalesSyncRequest` first.
2. New `DolibarrIntegrationDefaults` constant, e.g. `OrdersPath => "api/index.php/nopcommerce/orders"` (final path per Dolibarr module).
3. New `DolibarrHttpClient.PushOrderAsync(OrderSyncRequest)` copying `AckTransferAsync` (inherits base URL + `DOLAPIKEY`).
4. New `Infrastructure/OrderPaidEventConsumer : IConsumer<OrderPaidEvent>` — inject `DolibarrHttpClient`, settings, order/order-item services, `ILogger`; early-return if unconfigured (mirror Brevo `IsConfigured`); build request from `eventMessage.Order`; call `PushOrderAsync`; log. No DI/`plugin.json` change.
5. Reliability decision: fire-and-forget (simple, loses on outage) vs durable — consumer only marks "pending push" and the existing scheduled `SyncProductsTask` (`Services/SyncProductsTask.cs`, every 300s) does the retryable POST, matching the watermark/idempotency design in `docs/dolibarr-sold-stock-sync.md`. Recommend the durable path for money-adjacent sync.

## Open questions for the user

- Reuse `sales` payload or new whole-order `OrderSyncRequest`?
- Exact custom path + JSON contract of the Dolibarr receiver.
- Fire-and-forget vs durable enqueue + scheduled retry?
- `OrderPaidEvent` only, or also `OrderPlacedEvent` (`OrderProcessingService.cs:1590`) for COD/offline orders that may never reach Paid?

## Sources

- [nopCommerce events tutorial](https://docs.nopcommerce.com/en/developer/tutorials/events.html)
- [Dolibarr REST API (developer) wiki](https://wiki.dolibarr.org/index.php/Module_Web_Services_API_REST_(developer))
- [Dolibarr api/index.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/api/index.php)
- [Dolibarr api_access.class.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/api/class/api_access.class.php)
- [Dolibarr api_orders.class.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/commande/class/api_orders.class.php)
- [Dolibarr modulebuilder api_mymodule.class.php template](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/modulebuilder/template/class/api_mymodule.class.php)
- [Luracast Restler ANNOTATIONS.md](https://github.com/Luracast/Restler/blob/master/ANNOTATIONS.md)
