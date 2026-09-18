# Audit: Nop.Plugin.Misc.DolibarrIntegration integration readiness

Audit date 2026-09-16, branch `dolibarr-integration`, HEAD `8d41abe6d0`. Read-only audit of every
file under `src/Plugins/Nop.Plugin.Misc.DolibarrIntegration/` (excluding `obj/`), verified against
nopCommerce core source in this repo, the other plugins in this repo, and the official Dolibarr
sources. Every in-repo claim is cited `path:line`; external claims link the source.

Labels: **[confirmed]** = read in the code / fetched from the doc. **[suspected]** = needs the real
Dolibarr instance or a runtime to prove.

## Verdict

**Not ready. Do not integrate.** This is a partially-wired skeleton, not a working integration.
Only one of the five HTTP operations is reachable from any code path
(`NotifyOrderCompletedAsync`, called at `src/Plugins/Nop.Plugin.Misc.DolibarrIntegration/Services/EventConsumer.cs:53`);
the scheduled task that the entire documented design hangs off is a literal no-op
(`Services/SyncProductsTask.cs:329-332`). Top three blockers: **(1)** the admin configuration page
cannot render — `Views/Configure.cshtml:7` references `DolibarrIntegrationDefaults` with no `@using`
for the plugin root namespace, and `Views/_ViewImports.cshtml` does not supply one either, unlike
every other plugin in this repo that does the same thing; **(2)** a misconfigured or unconfigured
base URL throws inside the `DolibarrHttpClient` constructor
(`Services/DolibarrHttpClient.cs:31`), which happens during consumer resolution at
`src/Libraries/Nop.Services/Events/EventPublisher.cs:23` — *outside* the try/catch — and therefore
propagates into `ProcessOrderPaidAsync`, breaking checkout and admin "mark as paid"; **(3)** there is
no idempotency marker, no retry, no persistence and no logging anywhere in the plugin, so every
transient Dolibarr failure silently and permanently loses a sale. The Dolibarr side of this contract
(a custom `api/index.php/nopcommerce/...` module) also does not exist in stock Dolibarr and must be
built and verified before any of this can be tested end to end.

Severity tally: **7 blockers** (5 Critical, 2 High), **12 bugs / correctness issues**
(1 High, 7 Medium, 4 Low), **11 risks**.

## Resolution status (2026-09-18)

This audit is kept as the historical record of what "not ready" meant on 2026-09-16. Epic #29 and
its implementation tickets (#30-#39) closed all seven blockers below. Read the blocker sections
that follow for the original evidence; this table is only the after-state.

- **B1** (config page can't render) — **Closed.** `Views/_ViewImports.cshtml` now imports
  `Nop.Plugin.Misc.DolibarrIntegration`.
- **B2** (bad URL throws into checkout) — **Closed.** The URL is validated on save
  (`Validators/ConfigurationValidator.cs`), the `DolibarrHttpClient` constructor is now total
  (`Services/DolibarrHttpClient.cs`, `IsValidBaseUrl`), and the consumers early-return when
  unconfigured or disabled.
- **B3** (no logging/retry/persistence) — **Closed.** A durable pending-push queue
  (`Domain/PendingPush.cs`, `Services/PendingPushService.cs`, `Data/`) is drained on a schedule
  (`Services/DrainPendingPushesTask.cs`) with backoff, an attempt ceiling, and logging via
  `Nop.Services.Logging.ILogger`.
- **B4** (no idempotency) — **Closed, by contract change.** The frozen `order_completed` contract
  is idempotent on `orderid` on the Dolibarr side (see "Divergences from the documented design"
  below); the durable queue still guarantees delivery, which the ERP cannot do for us.
- **B5** (payload can't identify product/variant) — **Closed.** The push sends the nopCommerce
  product id (which the module resolves via an extrafield) and the configured size attribute
  (`DolibarrIntegrationSettings.SizeAttributeName`, default `Veličina`), not just the first
  attribute found.
- **B6** (pull side is a silent no-op) — **Closed, by disabling it.** The `sync_products` task is
  now registered with `Enabled = false` (`DolibarrIntegrationPlugin.cs`, Zettle precedent); its
  logic remains unreachable and out of scope, but it no longer misleads by running.
- **B7** (Dolibarr endpoints don't exist in stock Dolibarr) — **External prerequisite, accepted.**
  Out of scope for this repo; the `order_completed` contract this plugin now calls is the one the
  Dolibarr-side module actually implements (see epic #29's Implementation Decisions).

Housekeeping from the "Pre-integration checklist" item 11 is also done: `plugin.json`'s authorship
is corrected, sr-Latn locale resources are registered
(`DolibarrIntegrationPlugin.cs`, following the `Nop.Plugin.Payments.Intesa` pattern), and
[`docs/dolibarr-sold-stock-sync.md`](../../dolibarr-sold-stock-sync.md) is superseded rather than
left stale. The empty build-residue directory this note flagged is gone.

Not closed by this epic, and still open: the twelve lower-severity bugs/correctness issues and the
inbound (Dolibarr → nopCommerce) half of the integration remain as documented below, tracked as
future work rather than blockers to this slice.

## What the plugin does today

Factual map. Four of the five API operations are dead code — no caller anywhere in the repo
(verified with a repo-wide grep for each method name).

- **Plugin lifecycle** — `DolibarrIntegrationPlugin : BasePlugin, IMiscPlugin`
  (`DolibarrIntegrationPlugin.cs:13`). `InstallAsync` saves default settings
  (`:55`), registers the `sync_products` schedule task at 300s if absent (`:57-68`), adds six locale
  resources (`:70-78`). `UninstallAsync` deletes settings (`:89`), the task (`:91-93`) and the locale
  prefix (`:95`). Both halves are symmetric and correct.
- **Settings** — `Url`, `Token`, `WarehouseId` (`DolibarrIntegrationSettings.cs:13,18,23`). Nothing
  else is persisted: no watermark, no sync state, no product mapping.
- **Config UI** — `DolibarrIntegrationController` with `[AuthorizeAdmin]`, `[Area(AreaNames.ADMIN)]`,
  `[AutoValidateAntiforgeryToken]` (`Controllers/DolibarrIntegrationController.cs:15-17`) and
  `[CheckPermission(StandardPermission.Configuration.MANAGE_PLUGINS)]` on both actions (`:70,:88`).
  Warehouse dropdown built from `IWarehouseService.GetAllWarehousesAsync` (`:54`).
- **HTTP client** — `DolibarrHttpClient`, typed client registered
  `services.AddHttpClient<DolibarrHttpClient>().WithProxy()`
  (`Infrastructure/NopStartup.cs:22`). Constructor forces a trailing slash, sets `BaseAddress`,
  `Accept: application/json` and the `DOLAPIKEY` header (`Services/DolibarrHttpClient.cs:27-33`).
  Five operations:
  - `GetStatusAsync` → `GET api/index.php/nopcommerce/status` (`:46-54`, path `DolibarrIntegrationDefaults.cs:27`) — **dead code, no callers**.
  - `GetPendingTransfersAsync` → `GET .../transfers/pending?limit&warehouse_id&include_failed` (`:63-78`, path `DolibarrIntegrationDefaults.cs:32`) — **dead code**.
  - `GetTransferAsync` → `GET .../transfers/{id}` (`:85-93`, path `DolibarrIntegrationDefaults.cs:38`) — **dead code**.
  - `AckTransferAsync` → `POST .../transfers/{id}/ack` (`:101-111`, path `DolibarrIntegrationDefaults.cs:44`) — **dead code**.
  - `NotifyOrderCompletedAsync` → `POST .../order_completed` (`:118-124`, path `DolibarrIntegrationDefaults.cs:49`) — **the only live call**.
- **Order-paid push (the only working flow)** — `EventConsumer : IConsumer<OrderPaidEvent>`
  (`Services/EventConsumer.cs:12`) loads the order items (`:47`), maps each to an
  `OrderProductLine` (`:65-87`) and POSTs the list (`:53`). Consumers are auto-registered by
  reflection at `src/Presentation/Nop.Web.Framework/Infrastructure/NopStartup.cs:310-318`, so no DI
  wiring is needed — that part is right.
- **Payload sent** — a bare JSON **array** (not an object) of
  `{orderid, productid, attribute, attributeValue, quantity}`
  (`Domain/Api/Orders/OrderProductLine.cs:13,19,25,31,37`, serialized at
  `Services/DolibarrHttpClient.cs:120`).
- **Product sync task** — `SyncProductsTask : IScheduleTask`
  (`Services/SyncProductsTask.cs:16`). `ExecuteAsync()` **returns `Task.CompletedTask` and does
  nothing** (`:329-332`). All the real logic lives in `SyncProductAsync` (`:339-363`),
  `CreateProductAsync` (`:180-261`) and `UpdateProductAsync` (`:268-319`) — **none of which is
  called by anything in the repo**.
- **Sales-sync DTOs** — the entire `Domain/Api/Sales/` set (`SalesSyncRequest`,
  `SalesSyncRequestLine`, `SalesSyncResponse`, `SalesSyncResponseLine`, `SalesSyncLineStatus`) is
  **unreferenced**; no HTTP method sends or parses them.

**Build verification [confirmed].** `dotnet build` on the `.csproj` alone fails with 316 `CS0246`
errors, because `$(SolutionDir)` is undefined for a standalone project build and the
`ProjectReference` at `Nop.Plugin.Misc.DolibarrIntegration.csproj:40` resolves to nothing. Building
with the solution root supplied succeeds cleanly:
`dotnet build ... -p:SolutionDir=/home/demir/Workspace/nopCommerce/src/` → **Build succeeded, 0
errors, 1 warning**, and that one warning is in `Nop.Services` (`Connected
Services/EuropaCheckVatService/Reference.cs:328`, pre-existing), not in the plugin. The plugin
itself compiles warning-free. Note that a clean compile proves nothing about the Razor view — plugin
views are compiled at runtime, which is why blocker B1 below is invisible to the compiler.

**Committed build output: the suspicion is false [confirmed].** No `.dll`/`.pdb` is tracked.
`git ls-files` under the plugin returns only the 29 source files, and
`src/Presentation/Nop.Web/Plugins/*` is git-ignored at `.gitignore:185`. The odd nested
`src/Plugins/Nop.Plugin.Misc.DolibarrIntegration/src/Presentation/Nop.Web/Plugins/Misc.DolibarrIntegration/`
directory is **empty and untracked** — it is residue from someone running `dotnet build` on the
`.csproj` directly, where `$(OutputPath)` (`.csproj:12`) resolved relative to the project directory.
Harmless, but delete it.

## Blockers

### B1. The admin configuration page cannot render — missing `@using` for the plugin root namespace

- **Severity: Critical.** **[confirmed]**
- **What:** `Views/Configure.cshtml` references `DolibarrIntegrationDefaults.SystemName`, a type in
  namespace `Nop.Plugin.Misc.DolibarrIntegration`. The only `@using` in the file imports the
  *`.Models`* child namespace, which does not bring the parent into scope, and the plugin's
  `_ViewImports.cshtml` does not import the root namespace either. Plugin views are compiled by the
  Razor runtime compiler into a generated namespace, not the plugin's, so the symbol is unresolvable
  → `CS0103` at page render, HTTP 500 on the configuration screen.
- **Where:** `Views/Configure.cshtml:7` (the reference), `Views/Configure.cshtml:3` (the only
  `@using`, `.Models` only), `Views/_ViewImports.cshtml:7-13` (seven `@using` lines, none of them the
  plugin root namespace).
- **Why it matters:** The admin cannot configure the URL, token or warehouse — i.e. the plugin cannot
  be set up at all. Every other plugin in this repo that touches its `*Defaults` type from a view
  imports the root namespace, without exception:
  `src/Plugins/Nop.Plugin.Misc.Zettle/Views/_ViewImports.cshtml` (`@using Nop.Plugin.Misc.Zettle`),
  `src/Plugins/Nop.Plugin.Misc.Brevo/Views/_ViewImports.cshtml` (`@using Nop.Plugin.Misc.Brevo`), and
  inline at the top of the view in
  `src/Plugins/Nop.Plugin.Misc.PowerBI/Views/Configure.cshtml:1`,
  `src/Plugins/Nop.Plugin.Misc.Dynamics365/Views/Configure.cshtml:1`,
  `src/Plugins/Nop.Plugin.Misc.NopMobileApp/Views/Configure.cshtml:1`,
  `src/Plugins/Nop.Plugin.Misc.OmnibusDirective/Views/Configure.cshtml:1`,
  `src/Plugins/Nop.Plugin.Search.Lucene/Views/Configure.cshtml:1`,
  `src/Plugins/Nop.Plugin.Misc.WebApi.Frontend/Views/Configure.cshtml:1`.
- **Suggested fix:** Add `@using Nop.Plugin.Misc.DolibarrIntegration` to
  `Views/_ViewImports.cshtml` (Zettle/Brevo style) or to the top of `Views/Configure.cshtml`
  (PowerBI/Dynamics365 style). Then actually load the page in a running store — a compile pass will
  never catch this.

### B2. A bad or empty base URL throws during consumer construction and breaks the order flow

- **Severity: Critical.** **[confirmed]**
- **What:** `DolibarrHttpClient`'s constructor does `httpClient.BaseAddress = new Uri(baseUrl)` with
  no validation. `new Uri("erp.example.com/")` — an admin typing a hostname without a scheme —
  throws `UriFormatException` ("Invalid URI: The format of the URI could not be determined."),
  verified by running it on this machine's .NET 9.0.100 SDK. An unset `Url` produces `"/"`, which on
  Linux silently becomes `file:///` and then throws `NotSupportedException` ("The 'file' scheme is not
  supported.") at the first request, also verified. On Windows `new Uri("/")` throws in the
  constructor as well **[suspected — not verifiable on this Linux host]**.
- **Where:** `Services/DolibarrHttpClient.cs:27-31`; no URL validation in
  `Models/ConfigurationModel.cs:14-15` or `Controllers/DolibarrIntegrationController.cs:95`.
- **Why it matters:** The throw does not land in the event system's safety net. `EventPublisher`
  resolves all consumers **before** entering its try/catch —
  `var consumers = EngineContext.Current.ResolveAll<IConsumer<TEvent>>().ToList();` at
  `src/Libraries/Nop.Services/Events/EventPublisher.cs:23`, with the `try` only starting at `:26`.
  `ResolveAll` is `GetServiceProvider().GetServices(typeof(T))`
  (`src/Libraries/Nop.Core/Infrastructure/NopEngine.cs:186-188`), which constructs every registered
  consumer — including `EventConsumer`, whose constructor takes `DolibarrHttpClient`
  (`Services/EventConsumer.cs:25-30`). So the exception escapes `PublishAsync`, escapes
  `ProcessOrderPaidAsync` (`src/Libraries/Nop.Services/Orders/OrderProcessingService.cs:1092-1097`)
  and reaches:
  - `PlaceOrderAsync` — caught at `OrderProcessingService.cs:1603-1606`, turned into
    `result.AddError(exc.Message)`. **The order has already been inserted and the payment already
    taken**, but the customer is shown a payment error. Classic duplicate-order generator.
  - `MarkOrderAsPaidAsync` (`OrderProcessingService.cs:2522-2540`) — **no try/catch at all**. The
    admin gets a 500.
  - `CaptureAsync` (`:2467`) and the recurring-payment path (`:1966`) likewise.
- **Suggested fix:** Validate the URL in the controller before saving (`Uri.TryCreate` +
  `UriKind.Absolute` + scheme in `{http,https}`) *and* make the client constructor total — if the URL
  is missing or unparseable, leave `BaseAddress` null and have each method early-return or throw a
  typed, caught exception. Additionally add an `IsConfigured` guard at the top of
  `HandleEventAsync` mirroring `src/Plugins/Nop.Plugin.Misc.Brevo/Services/EventConsumer.cs:123-124`.

### B3. Every failure is silently lost — no logging, no retry, no persistence

- **Severity: Critical.** **[confirmed]**
- **What:** `NotifyOrderCompletedAsync` calls `EnsureSuccessStatusCode()`
  (`Services/DolibarrHttpClient.cs:123`) and nothing catches it. There is no `try`/`catch` in
  `EventConsumer` and **no `ILogger` reference anywhere in the plugin** — a grep for
  `ILogger|_logger|try|catch` across the whole plugin returns exactly two hits, the `try`/`catch`
  at `Services/SyncProductsTask.cs:349,357` in dead code.
- **Where:** `Services/DolibarrHttpClient.cs:123`, `Services/EventConsumer.cs:45-54`.
- **Why it matters:** `EventPublisher.PublishAsync` catches consumer exceptions and logs only
  `exception.Message` (`src/Libraries/Nop.Services/Events/EventPublisher.cs:34-49`). So a Dolibarr
  outage, a 401 from a wrong token, a 404 from a missing module, or a timeout produces one
  low-context line in the nop log and **the sale is never sent again**. No queue, no watermark, no
  "pending push" flag, no admin-visible status. Stock in Dolibarr drifts permanently and silently.
  This is exactly the failure mode `docs/agents/research/order-paid-dolibarr-sync.md:8` warned about
  and `docs/agents/research/order-paid-dolibarr-sync.md:52` recommended against ("Recommend the
  durable path for money-adjacent sync").
- **Suggested fix:** Wrap the push in try/catch, log via `Nop.Services.Logging.ILogger` the way
  `src/Plugins/Nop.Plugin.Misc.Brevo/Services/BrevoManager.cs:337-340` does, and persist a
  per-order-item "pushed" record so the scheduled task can retry. The watermark design in
  `docs/dolibarr-sold-stock-sync.md:38-72` already specifies this.

### B4. No idempotency — the same sale can be pushed to Dolibarr more than once

- **Severity: High.** **[confirmed]**
- **What:** Nothing records that an order was already pushed. The payload carries no idempotency key
  the Dolibarr side could dedupe on beyond `orderid` (`Domain/Api/Orders/OrderProductLine.cs:13`) —
  and the documented key, `nop_order_item_id`
  (`Domain/Api/Sales/SalesSyncRequestLine.cs:13`, `docs/dolibarr-sold-stock-sync.md:31-32`), is not
  sent at all; the `OrderItem.Id` is discarded in the mapper (`Services/EventConsumer.cs:79-86`).
- **Where:** `Services/EventConsumer.cs:45-54`; `Domain/Api/Orders/OrderProductLine.cs:8-39`.
- **Why it matters:** `OrderPaidEvent` is not guaranteed once-per-order.
  `CanMarkOrderAsPaid` blocks only `Cancelled`, `Paid`, `Refunded` and `Voided`
  (`src/Libraries/Nop.Services/Orders/OrderProcessingService.cs:2502-2515`) — a
  **partially-refunded** order can therefore be marked as paid again, publishing a second
  `OrderPaidEvent` (`:2539` → `:1097`) and pushing the *entire* order's lines a second time. A
  re-delivered HTTP request, an admin re-running a payment capture, or any future retry logic has the
  same effect. Dolibarr would double-decrement stock.
- **Suggested fix:** Send `nop_order_item_id` per line and make the Dolibarr endpoint idempotent on
  it (the `already_applied` status is already modelled at
  `Domain/Api/Sales/SalesSyncLineStatus.cs:16`), and/or persist a generic attribute / table row on
  the nop side marking the order pushed.

### B5. The payload cannot identify the product or the variant on the Dolibarr side

- **Severity: High.** **[confirmed]**
- **What:** Two defects in one payload.
  1. It sends the **nopCommerce** product id (`orderItem.ProductId` →
     `Services/EventConsumer.cs:83`, serialized as `productid`,
     `Domain/Api/Orders/OrderProductLine.cs:19`), not the Dolibarr product id. Dolibarr therefore has
     to hold a reverse `nop_product_id → product` map. The only place that map could come from is
     `TransferLine.nop_product_id` (`Domain/Api/Transfers/TransferLine.cs:121-122`), which is
     populated by the acknowledgement flow — **which is never executed** (see B6). So today the map
     is never populated and the push is unresolvable.
  2. It sends only the **first** attribute, by display name: `.FirstOrDefault()` on the parsed
     mappings (`Services/EventConsumer.cs:70`) and `.FirstOrDefault()?.Name` on the parsed values
     (`Services/EventConsumer.cs:75-76`). A jeans SKU with Size **and** Colour loses the second
     attribute entirely; Dolibarr cannot tell which variant was sold. For a store whose whole product
     model is attribute combinations (`Services/SyncProductsTask.cs:77` maps variant lines to
     `ManageInventoryMethod.ManageStockByAttributes`) this is fatal.
- **Where:** `Services/EventConsumer.cs:70,75-76,79-86`; `Domain/Api/Orders/OrderProductLine.cs:19,25,31`.
- **Why it matters:** Wrong stock will be decremented in the ERP, or none at all.
- **Suggested fix:** Send the Dolibarr product id (persist the mapping when the pull side runs) and
  either the full attribute set as a list, or the nop `ProductAttributeCombination.Id`, or the
  combination SKU (`Services/SyncProductsTask.cs:226` already writes the Dolibarr line `ref` into
  `combination.Sku`, which is the natural join key).

### B6. The entire pull side is unimplemented and unreachable — `SyncProductsTask` is a no-op

- **Severity: Critical.** **[confirmed]**
- **What:** The schedule task's only interface method returns immediately:
  `public Task ExecuteAsync() { return Task.CompletedTask; }`
  (`Services/SyncProductsTask.cs:329-332`, against
  `src/Libraries/Nop.Services/ScheduleTasks/IScheduleTask.cs:12`). The ~300 lines of product
  create/update logic above it hang off `SyncProductAsync` (`:339`), which has **no caller anywhere
  in the repo**. Likewise `GetStatusAsync`, `GetPendingTransfersAsync`, `GetTransferAsync` and
  `AckTransferAsync` have no callers.
- **Where:** `Services/SyncProductsTask.cs:329-332`; `Services/DolibarrHttpClient.cs:46,63,85,101`.
- **Why it matters:** Dolibarr → nopCommerce stock transfer, product creation, variant creation and
  acknowledgement — the entire documented inbound half of the integration
  (`docs/dolibarr-sold-stock-sync.md:15-23`) — does not run. The task is nevertheless installed
  **enabled** (`DolibarrIntegrationPlugin.cs:61`) and fires every 300 seconds
  (`DolibarrIntegrationDefaults.cs:16-17`), resolving seven services
  (`Services/SyncProductsTask.cs:32-38`) to do nothing.
- **Suggested fix:** Implement `ExecuteAsync` (pull pending transfers → per line `SyncProductAsync`
  → `AckTransferAsync` with the `pull_token`), or, if this half is out of scope for now, register the
  task with `Enabled = false` the way `src/Plugins/Nop.Plugin.Misc.Zettle/ZettlePlugin.cs:82-90` does
  and delete the dead HTTP methods so the next reader is not misled.

### B7. The Dolibarr endpoints this plugin calls do not exist in stock Dolibarr

- **Severity: Critical (external prerequisite).** **[confirmed for the plugin side; suspected for the
  customer's Dolibarr instance until inspected]**
- **What:** All five paths live under `api/index.php/nopcommerce/...`
  (`DolibarrIntegrationDefaults.cs:27,32,38,44,49`). Upstream Dolibarr ships `products`, `orders`,
  `stockmovements`, `warehouses` etc.; a `nopcommerce` namespace only appears if a custom module
  provides `htdocs/<module>/class/api_*.class.php`, and only when that module is enabled
  ([Dolibarr REST API developer wiki](https://wiki.dolibarr.org/index.php/Module_Web_Services_API_REST_(developer))).
- **Why it matters:** Without the PHP module, every call returns 404 and — per B3 — the failure is
  swallowed.
- **Suggested fix:** See "Dolibarr-side prerequisites" below. Do not schedule integration work until
  that module exists and `GET api/index.php/nopcommerce/status` returns 200 against the real
  instance.

## Bugs / correctness issues

### C1. No HTTP timeout — every other typed client in this repo sets one

- **Severity: Medium.** **[confirmed]** The constructor never touches `httpClient.Timeout`
  (`Services/DolibarrHttpClient.cs:25-36`), leaving the 100-second .NET default (verified by running
  it: `00:01:40`). Compare
  `src/Plugins/Nop.Plugin.Misc.Brevo/Services/MarketingAutomationHttpClient.cs:27` (10s),
  `src/Plugins/Nop.Plugin.Misc.Zettle/Services/ZettleHttpClient.cs:29` (configurable),
  `src/Plugins/Nop.Plugin.Misc.CloudflareImages/Services/CloudflareImagesHttpClient.cs:25`,
  `src/Plugins/Nop.Plugin.Tax.Avalara/Services/ItemClassificationHttpClient.cs:30`,
  `src/Libraries/Nop.Services/Common/NopHttpClient.cs:44`. An unreachable Dolibarr will hang the
  order-paid path — and therefore checkout — for up to 100 seconds per order.
  **Fix:** set `httpClient.Timeout` (10–20s) and expose it as a setting like Zettle does.

### C2. Deserialization results are never null-checked; the `?? string.Empty` guard is a no-op

- **Severity: Medium.** **[confirmed]** `JsonConvert.DeserializeObject<T>(responseString ?? string.Empty)`
  at `Services/DolibarrHttpClient.cs:53,77,92,110`. `HttpContent.ReadAsStringAsync` never returns
  null, so the `??` is dead; and `DeserializeObject<T>("")` returns **null**, which is handed
  straight back to callers that do not check. Any empty-body 200 (a common PHP outcome) becomes a
  `NullReferenceException` downstream. **Fix:** check for empty content and for a null result, and
  surface a typed error.

### C3. The order-completed body is a bare JSON array, breaking the plugin's own DTO convention

- **Severity: Medium.** **[confirmed]** `JsonConvert.SerializeObject(lines)` where `lines` is an
  `IList<OrderProductLine>` (`Services/DolibarrHttpClient.cs:118-120`) sends `[ {...}, {...} ]`.
  Every other request in the plugin sends an object with a `lines` array
  (`Domain/Api/Sales/SalesSyncRequest.cs:13-14`,
  `Domain/Api/Transfers/TransferAckRequest.cs:31-32`). A bare array leaves no room for envelope
  fields (order id once, currency, timestamp, schema version) and is awkward for a Restler-based
  Dolibarr handler, which binds named body parameters
  ([Restler annotations](https://github.com/Luracast/Restler/blob/master/ANNOTATIONS.md)).
  **Fix:** wrap in an `OrderCompletedRequest { order_id, paid_at, lines[] }`.

### C4. JSON key naming is inconsistent within the same DTO

- **Severity: Low.** **[confirmed]** `orderid`, `productid`, `attribute`, `quantity` are lowercase,
  but `attributeValue` is camelCase (`Domain/Api/Orders/OrderProductLine.cs:13,19,25,31,37`), while
  every other DTO in the plugin uses snake_case (`nop_order_item_id`, `dolibarr_product_id`,
  `pull_token`, `stock_in_webshop_warehouse` — `Domain/Api/Sales/SalesSyncRequestLine.cs:13,19`,
  `Domain/Api/Transfers/TransferAckRequest.cs:13`, `Domain/Api/Transfers/TransferLine.cs:109`).
  **Fix:** snake_case throughout (`order_id`, `product_id`, `attribute_value`).

### C5. Settings are not multi-store aware, unlike the repo's reference plugin

- **Severity: Medium.** **[confirmed]** The controller loads and saves with no store scope
  (`Controllers/DolibarrIntegrationController.cs:73,94,99`) and the model/view have no
  `*_OverrideForStore` fields (`Models/ConfigurationModel.cs:14-25`,
  `Views/Configure.cshtml:10-48`). But settings are **resolved per current store** at DI time —
  `services.AddScoped(setting, sp => ... LoadSettingAsync(setting, storeId))` at
  `src/Presentation/Nop.Web.Framework/Infrastructure/NopStartup.cs:276-287`. Brevo does it properly:
  `GetActiveStoreScopeConfigurationAsync()` +
  `SaveSettingOverridablePerStoreAsync` (`src/Plugins/Nop.Plugin.Misc.Brevo/Controllers/BrevoController.cs:98-99,361`)
  and a `StoreScopeConfigurationViewComponent` in the view
  (`src/Plugins/Nop.Plugin.Misc.Brevo/Views/Configure.cshtml:9`).
  **Impact:** single-store Casaba Jeans is unaffected today, but any per-store override that exists
  in the `Setting` table becomes invisible and unmanageable from this page.
  **Fix:** adopt the Brevo pattern, or document explicitly that this plugin is single-store only.

### C6. `TransactionScope` spanning many repository calls will try to escalate to a distributed transaction

- **Severity: High, but latent (the code path is dead).** **[suspected — needs a runtime to confirm]**
  `SyncProductAsync` opens one ambient `TransactionScope`
  (`Services/SyncProductsTask.cs:351`) around `CreateProductAsync`/`UpdateProductAsync`, which
  perform dozens of separate repository operations. nopCommerce's data layer creates a **new
  `DataConnection` per operation** (`using var currentConnection = CreateDataConnection();` —
  `src/Libraries/Nop.Data/DataProviders/MsSqlDataProvider.cs:161,178,194,207,234,260`) and the data
  provider is registered transient (`src/Libraries/Nop.Data/NopDbStartup.cs:58`). Core only ever
  wraps a *single* data operation in a scope
  (`src/Libraries/Nop.Data/EntityRepository.cs:444-446,465-467,635,669,703,721`) — the plugin is the
  only place in the repo that does otherwise (grep for `TransactionScope`: 7 hits, 6 in
  `EntityRepository.cs`, 1 in this plugin). Multiple connections enlisting in one ambient transaction
  promotes to a distributed transaction, and .NET's distributed-transaction support is
  MSDTC/Windows-only; on Linux it throws `PlatformNotSupportedException`
  ([dotnet/runtime#715](https://github.com/dotnet/runtime/issues/715),
  [dotnet/runtime#71769](https://github.com/dotnet/runtime/issues/71769)).
  **Fix:** verify on the target host before enabling the pull side; if it escalates, drop the scope
  and make the operation idempotent/resumable instead (which it needs to be anyway).

### C7. Non-variant transfer lines create duplicate products on every re-run

- **Severity: Medium (dead path today).** **[confirmed]** The "does this product already exist?" SKU
  lookup is gated on `hasAttributes`:
  `var product = hasAttributes && !string.IsNullOrEmpty(mappedProduct.Sku) ? await _productService.GetProductBySkuAsync(...) : null;`
  (`Services/SyncProductsTask.cs:186-188`). A simple (non-variant) line always falls through to
  `InsertProductAsync` (`:193`). Re-pulling the same transfer creates a second product with the same
  SKU — `GetProductBySkuAsync` is not unique-constrained, it just takes the first
  (`src/Libraries/Nop.Services/Catalog/ProductService.cs:1301-1316`).
  **Fix:** look up by SKU for every line, not only variants.

### C8. Stock is written directly, bypassing `IProductService.AdjustInventoryAsync`

- **Severity: Medium (dead path today).** **[confirmed]** The task assigns
  `product.StockQuantity` / `combination.StockQuantity` by hand and then calls
  `AddStockQuantityHistoryEntryAsync` itself
  (`Services/SyncProductsTask.cs:228,233-234,239-243,248,250-251,276,280-281,312,315-316`).
  `AdjustInventoryAsync` does more than that: it also runs `ApplyLowStockActivityAsync` and the
  low-stock notification (`src/Libraries/Nop.Services/Catalog/ProductService.cs:1702-1747` for the
  simple case, `:1749-1775` for the combination case). Signature at
  `src/Libraries/Nop.Services/Catalog/IProductService.cs:434`.
  **Impact:** a product auto-unpublished / buy-button-disabled by `LowStockActivity` when it sold out
  will **stay** unpublished after Dolibarr restocks it. Restocking silently fails to put the product
  back on sale.
  **Fix:** call `AdjustInventoryAsync(product, +qty, attributesXml, message)` and let core handle
  history and low-stock activity.

### C9. Stock-history warehouse id is inconsistent between the create and update paths

- **Severity: Low (dead path today).** **[confirmed]** Create writes history against the configured
  warehouse `_dolibarrIntegrationSettings.WarehouseId`
  (`Services/SyncProductsTask.cs:234,243,251`); update writes it against whatever the product happens
  to carry, `product.WarehouseId` (`:281,316`). For a product that predates the plugin those differ
  (or are `0`). **Fix:** use one source of truth.

### C10. Existing products are forcibly flipped to single-warehouse

- **Severity: Medium (dead path today).** **[confirmed]**
  `product.WarehouseId = _dolibarrIntegrationSettings.WarehouseId; product.UseMultipleWarehouses = false;`
  (`Services/SyncProductsTask.cs:255-256`) runs unconditionally at the end of `CreateProductAsync`,
  including for a product that was found by SKU rather than created (`:186-197`). Any existing
  multi-warehouse inventory configuration (`ProductWarehouseInventory` rows) is orphaned without
  being migrated. **Fix:** only set these on freshly inserted products, or refuse the line and log.

### C11. Pound weights are stored as if they were kilograms

- **Severity: Low.** **[confirmed]**
  `Weight = item.WeightUnits == 99 ? item.Weight : item.Weight * (decimal)Math.Pow(10, item.WeightUnits)`
  (`Services/SyncProductsTask.cs:75`). The comment acknowledges `99 = pound is not metric` but then
  passes the number through unconverted, so 2 lb becomes 2 kg. The `Math.Pow`→`decimal` cast is also
  lossy for exotic exponents and overflows `decimal` for large positive ones (verified: an exponent of
  99 throws `OverflowException`) — currently unreachable only because 99 is special-cased.
  **Fix:** convert pounds (`* 0.45359237m`) or reject the line; use a lookup table of exact decimal
  factors rather than `Math.Pow`.

### C12. Date fields are typed `DateTime`; Dolibarr commonly returns integer timestamps

- **Severity: Medium.** **[suspected — needs the real module's responses]**
  `StatusResponse.ServerTime` (`Domain/Api/Status/StatusResponse.cs:32`),
  `TransfersPendingResponse.ServerTime` (`Domain/Api/Transfers/TransfersPendingResponse.cs:14`) and
  `Transfer.DateCreation` (`Domain/Api/Transfers/Transfer.cs:80`) are non-nullable `DateTime`.
  Dolibarr's REST layer generally serialises dates as Unix timestamps; Newtonsoft cannot bind an
  integer to `DateTime` and will throw. There is also no timezone/`DateTimeKind` policy anywhere in
  the plugin. The outbound side has the mirror problem: `SalesSyncRequestLine.SoldAt` is typed
  `string` with the format pinned only in a comment
  (`Domain/Api/Sales/SalesSyncRequestLine.cs:29-32`), and the live `OrderProductLine` sends no
  timestamp at all (`Domain/Api/Orders/OrderProductLine.cs:8-39`).
  **Fix:** agree the wire format with the Dolibarr module (recommend ISO-8601 with offset, as
  `docs/dolibarr-sold-stock-sync.md:59-60` already specifies) and add a converter or use `long`.

## Risks & potential problems

- **Stock drift on the nop side is structural, not incidental** **[confirmed]**. nopCommerce
  decrements stock at **order placement**
  (`src/Libraries/Nop.Services/Orders/OrderProcessingService.cs:1310`, `-sc.Quantity`), not at
  payment. The plugin reports at **paid** (`Services/EventConsumer.cs:45`). So: a bank-transfer or
  COD order that is placed but never paid decrements nop stock and is never reported to Dolibarr; and
  a cancelled or returned order restocks nop
  (`ReturnOrderStockAsync`, `OrderProcessingService.cs:244-253`, positive `AdjustInventoryAsync` at
  `:252`) with **no** compensating message to Dolibarr. There is no consumer for
  `OrderCancelledEvent`, `OrderRefundedEvent` or anything else — `EventConsumer` implements exactly
  one interface (`Services/EventConsumer.cs:12`). The two systems will diverge in normal operation.
- **No `IsConfigured` guard** **[confirmed]**. Unlike
  `src/Plugins/Nop.Plugin.Misc.Brevo/Services/EventConsumer.cs:123-124`, the handler runs
  unconditionally, so an installed-but-unconfigured plugin attempts an HTTP call on every paid order
  and (per B2/B3) either errors the order flow or spams the log.
- **Zero observability** **[confirmed]**. No log lines, no admin status panel, no "last sync"
  display, no use of the already-modelled `StatusResponse` (`Domain/Api/Status/StatusResponse.cs`)
  or a "test connection" button. An operator cannot tell whether the integration is working. Contrast
  `docs/dolibarr-sold-stock-sync.md:76-79`, which required exactly this.
- **Token handling** **[confirmed, convention-conformant]**. The token is stored in plaintext in the
  `Setting` table (`Controllers/DolibarrIntegrationController.cs:96,99`) and rendered back into the
  page HTML as a `value` attribute (`Views/Configure.cshtml:28`). This *matches* nopCommerce house
  style — the same `html-attributes="@(new { value = Model.X })"` appears in
  `src/Plugins/Nop.Plugin.Misc.Omnisend/Views/Configure.cshtml:25`,
  `src/Plugins/Nop.Plugin.Misc.Zettle/Views/Configure.cshtml:108`,
  `src/Plugins/Nop.Plugin.Tax.Avalara/Views/Configuration/_Configuration.cshtml:32`,
  `src/Plugins/Nop.Plugin.Payments.PayPalCommerce/Views/Admin/Configure.cshtml:275` — so it is not a
  deviation, but it does mean any admin with `MANAGE_PLUGINS` can read the Dolibarr API key in page
  source. Dolibarr API keys authenticate as a full Dolibarr user
  ([api_access.class.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/api/class/api_access.class.php)),
  so scope that user tightly.
- **No HTTPS enforcement** **[confirmed]**. `Services/DolibarrHttpClient.cs:27-31` accepts any
  scheme — `ftp://` parses fine (verified) — and the token would go over plaintext HTTP.
- **SSRF surface is real but low** **[confirmed]**. The base URL is attacker-controllable only by an
  admin holding `MANAGE_PLUGINS` (`Controllers/DolibarrIntegrationController.cs:70,88`), so this is
  privilege-consistent; still worth an allow-list or at minimum scheme validation.
- **Everything is pushed, unfiltered** **[confirmed]**. `Services/EventConsumer.cs:47-51` maps every
  order item with no filter on `ManageInventoryMethod`, `IsDownload`, gift cards, or whether the
  product came from Dolibarr at all. Dolibarr will receive lines for products it has never heard of.
- **Order-flow latency coupling** **[confirmed]**. The push is inline and synchronous inside
  `ProcessOrderPaidAsync`, so Dolibarr's response time is added to checkout (see C1: up to 100s).
- **Overlapping schedule-task runs are prevented** **[confirmed, no finding]**. `ScheduleTaskRunner`
  wraps execution in a distributed lock keyed on the task type
  (`src/Libraries/Nop.Services/ScheduleTasks/ScheduleTaskRunner.cs:141`) and disables the task on
  error only when `StopOnError` is set (`:149`) — the plugin sets `StopOnError = false`
  (`DolibarrIntegrationPlugin.cs:62`), which is the right choice. The task type string is resolved
  by name across loaded assemblies (`ScheduleTaskRunner.cs:48-53`), so the non-assembly-qualified
  string at `DolibarrIntegrationDefaults.cs:17` is fine and matches
  `src/Plugins/Nop.Plugin.Misc.Brevo/BrevoDefaults.cs:59`.
- **Localization is English-only** **[confirmed]**. Six resources, all English
  (`DolibarrIntegrationPlugin.cs:72-77`). The store is Serbian (sr-Latn). Not a bug, but the config
  page will be untranslated. The view's only other string is core's `Admin.Common.Save`
  (`Views/Configure.cshtml:43`), which is already localized.
- **Metadata is boilerplate** **[confirmed]**. `plugin.json:7` claims `"Author": "nopCommerce team"`
  for a bespoke fork plugin; `.csproj:5-7` likewise carries Nop Solutions copyright. Cosmetic, but
  misleading for provenance.
- **Async correctness is clean** **[confirmed, no finding]**. No `async void`, no `.Result`, no
  `.Wait()`, no missing `await` anywhere in the plugin. No `ConfigureAwait` calls either — which
  matches core, where the convention is to omit them. **No cancellation tokens** are threaded through
  the HTTP calls, but neither `IScheduleTask.ExecuteAsync`
  (`src/Libraries/Nop.Services/ScheduleTasks/IScheduleTask.cs:12`) nor `IConsumer<T>` offers one, so
  this matches the rest of the codebase.
- **Newtonsoft vs System.Text.Json** **[confirmed, no finding]**. The plugin uses Newtonsoft
  consistently (`Services/DolibarrHttpClient.cs:4` and every DTO), matching the convention documented
  at `docs/agents/research/order-paid-dolibarr-sync.md:7`. No mixing.

Areas checked and found clean, explicitly: controller authorization (all three attributes plus
`CheckPermission` on both actions — `Controllers/DolibarrIntegrationController.cs:15-17,70,88`);
Install/Uninstall symmetry (`DolibarrIntegrationPlugin.cs:53-98`); locale resource keys referenced by
the view all exist (`Models/ConfigurationModel.cs:14,17,22` vs
`DolibarrIntegrationPlugin.cs:72-77`); schedule-task registration/unregistration; typed-client
registration (`Infrastructure/NopStartup.cs:22`, identical to
`src/Plugins/Nop.Plugin.Misc.Brevo/Infrastructure/NopStartup.cs:23`); relative-path handling — every
endpoint constant is relative **without** a leading slash
(`DolibarrIntegrationDefaults.cs:27,32,38,44,49`), so the base path is preserved (verified: with base
`https://host/dolibarr/`, `"api/index.php/..."` → `https://host/dolibarr/api/index.php/...`, whereas
a leading slash would have dropped `/dolibarr`); and the trailing-slash normalisation at
`Services/DolibarrHttpClient.cs:28-29` is correct.

## Dolibarr-side prerequisites

**[confirmed]** Stock Dolibarr has no `nopcommerce` API namespace. A custom module must provide
`htdocs/<module>/class/api_nopcommerce.class.php`, extend `DolibarrApi`, declare routes via Restler
docblock annotations, and be **enabled** — the framework auto-detects `htdocs/*/class/api_*.class.php`
and unavailable actions usually mean the module is off
([wiki](https://wiki.dolibarr.org/index.php/Module_Web_Services_API_REST_(developer)),
[modulebuilder template](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/modulebuilder/template/class/api_mymodule.class.php),
[Restler annotations](https://github.com/Luracast/Restler/blob/master/ANNOTATIONS.md)).

Auth: the plugin sends `DOLAPIKEY` (`DolibarrIntegrationDefaults.cs:22`, set at
`Services/DolibarrHttpClient.cs:33`), which is what Dolibarr reads (`$_SERVER['HTTP_DOLAPIKEY']`,
matched against `llx_user.api_key`, 401 on missing or invalid) —
[api_access.class.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/api/class/api_access.class.php).
Correct, no change needed.

Endpoints the Dolibarr module must implement, with the exact shapes this plugin sends and expects:

1. **`GET api/index.php/nopcommerce/status`** — `DolibarrIntegrationDefaults.cs:27`. Response must
   deserialize into `Domain/Api/Status/StatusResponse.cs:8-44`:
   `{ "status": str, "dolibarr_version": str, "module_version": str, "server_time": <see C12>,
   "webshop_warehouse_id": int, "pending_transfers": int }`.
2. **`GET api/index.php/nopcommerce/transfers/pending?limit=&warehouse_id=&include_failed=`** —
   query built at `Services/DolibarrHttpClient.cs:65-70`, path `DolibarrIntegrationDefaults.cs:32`.
   Response → `Domain/Api/Transfers/TransfersPendingResponse.cs:8-32`:
   `{ "server_time", "webshop_warehouse_id", "count", "transfers": [Transfer] }`.
3. **`GET api/index.php/nopcommerce/transfers/{id}`** — `DolibarrIntegrationDefaults.cs:38`.
   Response → `Domain/Api/Transfers/Transfer.cs:8-86`:
   `{ "transfer_id", "ref", "label", "status", "origin", "stock_already_moved", "sync_flag",
   "sync_attempts", "pull_token", "source_warehouse": {"id","ref","label"}, "webshop_warehouse":
   {...}, "date_creation", "lines": [TransferLine] }`, where each `TransferLine`
   (`Domain/Api/Transfers/TransferLine.cs:8-134`) is
   `{ "line_id", "product_id", "ref", "label", "description", "barcode", "price", "price_ttc",
   "tva_tx", "weight", "weight_units", "is_variant", "parent": {"product_id","ref","label"},
   "attributes": [{"attribute_id","attribute_ref","attribute_label","value_id","value_ref",
   "value_label"}], "qty", "batch", "stock_in_webshop_warehouse", "stock_in_source_warehouse",
   "nop_product_id", "nop_combination_id", "sync_flag" }`.
4. **`POST api/index.php/nopcommerce/transfers/{id}/ack`** — `DolibarrIntegrationDefaults.cs:44`.
   Request body (`Domain/Api/Transfers/TransferAckRequest.cs:8-32`):
   `{ "pull_token": str, "success": bool, "error": str?, "lines": [ {"line_id": int,
   "success": bool, "nop_product_id": int?, "nop_combination_id": int?, "error": str} ] }`.
   Response (`Domain/Api/Transfers/TransferAckResponse.cs:8-44`):
   `{ "transfer_id", "ref", "status", "sync_flag", "already_synced", "message" }`.
   **This is where Dolibarr learns the `nop_product_id` mapping** that B5 depends on.
5. **`POST api/index.php/nopcommerce/order_completed`** — `DolibarrIntegrationDefaults.cs:49`. The
   only endpoint actually exercised today. Request body is a **bare array**
   (`Services/DolibarrHttpClient.cs:120`, and see C3):
   `[ { "orderid": int, "productid": int, "attribute": str|null, "attributeValue": str|null,
   "quantity": int } ]`. No response body is read (`Services/DolibarrHttpClient.cs:118-124` returns
   `Task`, not `Task<T>`), only the status code. The module must be **idempotent on its own** because
   nopCommerce sends no idempotency key (B4).
6. **`POST api/index.php/nopcommerce/sales`** — specified in
   `Domain/Api/Sales/SalesSyncRequest.cs:6` and `docs/dolibarr-sold-stock-sync.md:33`, DTOs fully
   written, **never called**. Decide whether this or `order_completed` is the real contract; shipping
   both invites divergence.

For reference on what the module will have to do internally: a stock decrement in Dolibarr is
`POST /stockmovements` with mandatory `product_id`, `warehouse_id`, `qty` (negative to decrease),
plus optional `type`, `batch`, `movementcode`, `label`, `price`, `datem`
([api_stockmovements.class.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/product/stock/class/api_stockmovements.class.php)).
Creating an actual sales order upstream is the three-step `POST /orders` → `POST /orders/{id}/lines`
→ `POST /orders/{id}/validate` flow
([api_orders.class.php](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/commande/class/api_orders.class.php)),
which is precisely the friction the custom single-shot endpoint exists to avoid
(`docs/agents/research/order-paid-dolibarr-sync.md:39`).

## Divergences from the documented design

Against `docs/agents/research/order-paid-dolibarr-sync.md` and `docs/dolibarr-sold-stock-sync.md`:

- **Durable push was recommended; fire-and-forget was built.**
  `order-paid-dolibarr-sync.md:52` explicitly recommends the durable path ("consumer only marks
  'pending push' and the existing scheduled `SyncProductsTask` … does the retryable POST … Recommend
  the durable path for money-adjacent sync"). The implementation POSTs inline with no persistence
  (`Services/EventConsumer.cs:53`) and leaves the task empty (`Services/SyncProductsTask.cs:329-332`).
  This is the single largest divergence and the root of B3 and B4.
- **The documented `sales` contract was abandoned, not reused.**
  `order-paid-dolibarr-sync.md:34` flagged "confirm reuse vs new whole-order DTO";
  `dolibarr-sold-stock-sync.md:31-34` pinned `POST /api/index.php/nopcommerce/sales` with
  `nop_order_item_id` as the idempotency key. A new `order_completed` endpoint and
  `OrderProductLine` DTO were invented instead (`DolibarrIntegrationDefaults.cs:49`,
  `Domain/Api/Orders/OrderProductLine.cs`), and the `sales` DTOs were left in the tree as dead code.
  The open question at `order-paid-dolibarr-sync.md:56` was never answered — it was answered twice,
  contradictorily.
- **The idempotency key was dropped.** `dolibarr-sold-stock-sync.md:31-32`: "Idempotency key is
  nopCommerce's own order-item id (`nop_order_item_id`), reused as-is — do not invent a new id."
  The live payload has no order-item id (`Domain/Api/Orders/OrderProductLine.cs:8-39`).
- **The watermark was never implemented.** `dolibarr-sold-stock-sync.md:38-47,68-72` requires a
  persisted watermark advanced only on a fully successful batch. `DolibarrIntegrationSettings.cs`
  holds three fields, none of them a watermark.
- **Logging was required and is absent.** `dolibarr-sold-stock-sync.md:76-79` ("Log batch size,
  applied/already_applied/failed counts, and any per-line errors … needed to debug stuck watermarks
  in production"). Zero logging exists (B3).
- **Batching was required; single-shot per order was built.** `dolibarr-sold-stock-sync.md:48-60`
  describes a batched, watermarked run. The implementation sends one request per paid order.
- **"Report only when nop stock is actually decremented" is not satisfied.**
  `dolibarr-sold-stock-sync.md:28-30` and its open question at `:96` ("order paid, or shipped?").
  In this codebase stock is decremented at **placement**
  (`src/Libraries/Nop.Services/Orders/OrderProcessingService.cs:1310`), not at paid — so the chosen
  trigger does not match the stated rule. See the stock-drift risk above.
- **The blocking dependency was never resolved.** `dolibarr-sold-stock-sync.md:15-23` calls the
  nop-product → `dolibarr_product_id` mapping a *blocking dependency* and says to flag it before
  starting. It was not built and not stubbed; the push simply sends the nop id instead (B5).
- **Consumer placement.** `order-paid-dolibarr-sync.md:25,51` suggested `Infrastructure/`; the class
  lives at `Services/EventConsumer.cs`. Trivial — `Services/` matches Brevo
  (`src/Plugins/Nop.Plugin.Misc.Brevo/Services/EventConsumer.cs`). Not a finding.
- **`docs/dolibarr-sold-stock-sync.md:7-13` is now stale** — it states "nothing implemented yet",
  "no settings class, no HTTP client". Update or supersede it.

## Pre-integration checklist

Ordered. Do not start at step 5.

1. **Decide the contract with the Dolibarr side.** One endpoint, not two: either `order_completed`
   or `sales`. Freeze the JSON shape (object envelope, snake_case, `nop_order_item_id`,
   `dolibarr_product_id`, ISO-8601 `sold_at`). Delete whichever DTO set loses.
2. **Get the Dolibarr custom module built and enabled**, implementing the endpoints in section 7.
   Prove it with `curl -H "DOLAPIKEY: …" https://<host>/api/index.php/nopcommerce/status`.
3. **Fix B1** (add `@using Nop.Plugin.Misc.DolibarrIntegration`) and **load the config page in a
   running store** — it has demonstrably never been opened.
4. **Fix B2**: validate the URL on save (absolute, `http`/`https`), make the client constructor
   total, and add an `IsConfigured` early-return in `HandleEventAsync`.
5. **Fix B3**: try/catch + `ILogger` around every outbound call, and set an explicit
   `httpClient.Timeout` (C1).
6. **Fix B4/B5**: send `nop_order_item_id` and a Dolibarr-resolvable product identity (Dolibarr
   product id, or the combination SKU), and send **all** attributes, not just the first.
7. **Decide the trigger**: `OrderPaidEvent` alone leaves COD/bank-transfer orders unreported and
   cancellations/returns un-compensated. Either move to `OrderPlacedEvent` (matching where nop
   actually decrements stock) or add consumers for the cancel/return/refund events.
8. **Build the durable path** the design doc asked for: persist "pending push" rows, have
   `SyncProductsTask.ExecuteAsync` drain and retry them, advance a watermark only on full success,
   and log counts.
9. **Implement or explicitly disable the pull side.** If it is out of scope for round one, register
   the schedule task with `Enabled = false` (Zettle pattern,
   `src/Plugins/Nop.Plugin.Misc.Zettle/ZettlePlugin.cs:84`) and delete the four unreachable HTTP
   methods plus `SyncProductAsync`. If it is in scope, first settle C6 (TransactionScope on the
   target host), C7, C8 and C10.
10. **Add an admin status panel**: last successful sync, pending/failed count, and a "Test
    connection" button wired to the already-written `GetStatusAsync`.
11. **Housekeeping**: delete the empty
    `src/Plugins/Nop.Plugin.Misc.DolibarrIntegration/src/` build residue; fix `plugin.json:7`
    authorship; add sr-Latn locale resources; refresh `docs/dolibarr-sold-stock-sync.md:7-13`.
12. **Test end to end on staging**: place and pay an order with a two-attribute product; kill
    Dolibarr mid-flight and confirm the sale is retried, not lost; replay the same order and confirm
    Dolibarr does not double-decrement; cancel an order and confirm the compensating movement.

## Sources

External sources actually fetched for this audit:

- [Dolibarr `api_access.class.php`](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/api/class/api_access.class.php) — `DOLAPIKEY` header handling, `llx_user.api_key` lookup, 401 responses.
- [Dolibarr `api_stockmovements.class.php`](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/product/stock/class/api_stockmovements.class.php) — `POST /stockmovements` signature and mandatory fields.
- [Dolibarr `api_orders.class.php`](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/commande/class/api_orders.class.php) — built-in three-step order creation (referenced via `docs/agents/research/order-paid-dolibarr-sync.md:39`).
- [Dolibarr REST API (developer) wiki](https://wiki.dolibarr.org/index.php/Module_Web_Services_API_REST_(developer)) — custom `api_*.class.php` auto-detection, module-must-be-enabled, URL shape.
- [Dolibarr modulebuilder `api_mymodule.class.php` template](https://github.com/Dolibarr/dolibarr/blob/develop/htdocs/modulebuilder/template/class/api_mymodule.class.php)
- [Luracast Restler `ANNOTATIONS.md`](https://github.com/Luracast/Restler/blob/master/ANNOTATIONS.md) — `@url` route annotations.
- [dotnet/runtime#715 — distributed transactions are Windows/MSDTC only](https://github.com/dotnet/runtime/issues/715)
- [dotnet/runtime#71769 — cross-platform distributed transactions](https://github.com/dotnet/runtime/issues/71769)
