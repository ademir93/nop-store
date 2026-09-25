using System.Net;
using System.Text;
using FluentAssertions;
using FluentMigrator.Runner;
using Moq;
using Newtonsoft.Json.Linq;
using Nop.Core.Caching;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Tax;
using Nop.Data;
using Nop.Plugin.Misc.DolibarrIntegration;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using Nop.Services.Catalog;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Seo;
using Nop.Tests.Nop.Services.Tests;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.DolibarrIntegration;

//[DEBUG-7c1e] throwaway loop: transfer a variant, order it, publish OrderPaidEvent
[TestFixture]
public class DebugTransferThenOrderTests : ServiceTest
{
    private const string SizeAttribute = "Veličina";
    private const string AckResponse = "{\"transfer_id\":1,\"ref\":\"T\",\"status\":2,\"sync_flag\":true,\"already_synced\":false,\"message\":\"ok\"}";
    private static int _nextId = 900000;

    [OneTimeSetUp]
    public void SetUpFixture() => PendingPushTestSchema.EnsureCreated(GetService<IMigrationRunner>());

    private static DolibarrIntegrationSettings Settings(string sizeName) => new()
    {
        Enabled = true, Url = "https://dolibarr.example.com/", Token = "token", WarehouseId = 1, SizeAttributeName = sizeName
    };

    [TestCase(null, SizeAttribute, SizeAttribute, TestName = "fresh")]
    [TestCase(null, "velicina", SizeAttribute, TestName = "Dolibarr label velicina without diacritic")]
    [TestCase("decomposed", SizeAttribute, SizeAttribute, TestName = "existing nop attribute in NFD")]
    [TestCase("Veličina ", SizeAttribute, SizeAttribute, TestName = "existing nop attribute with trailing space")]
    [TestCase(null, "Veličina ", SizeAttribute, TestName = "Dolibarr label with trailing space")]
    [TestCase(null, SizeAttribute, "Veličina ", TestName = "setting with trailing space")]
    [TestCase(null, SizeAttribute, "decomposed", TestName = "setting in NFD")]
    public async Task ItQueuesAnOrderOnATransferredVariant(string existingNopName, string dolibarrLabel, string settingName)
    {
        string Resolve(string s) => s == "decomposed" ? SizeAttribute.Normalize(NormalizationForm.FormD) : s;
        var productAttributeService = GetService<IProductAttributeService>();
        if (existingNopName != null)
            await productAttributeService.InsertProductAttributeAsync(new ProductAttribute { Name = Resolve(existingNopName) });

        var id = Interlocked.Increment(ref _nextId);
        var parentRef = $"dbg-{id}";
        var line = new JObject
        {
            ["line_id"] = id, ["product_id"] = id, ["ref"] = $"{parentRef}_M", ["label"] = "Jeans M",
            ["price"] = 49.9, ["price_ttc"] = 59.88, ["weight"] = 0.5, ["weight_units"] = 0, ["is_variant"] = true,
            ["parent"] = new JObject { ["product_id"] = 1, ["ref"] = parentRef, ["label"] = "Jeans" },
            ["attributes"] = new JArray(new JObject { ["attribute_ref"] = "VELIčINA", ["attribute_label"] = dolibarrLabel, ["value_ref"] = "M", ["value_label"] = "M" }),
            ["qty"] = new JValue(5.0), ["sync_flag"] = false
        };
        var pending = new JObject
        {
            ["webshop_warehouse_id"] = 9, ["count"] = 1,
            ["transfers"] = new JArray(new JObject { ["transfer_id"] = id, ["ref"] = "T", ["status"] = 1, ["pull_token"] = "t", ["lines"] = new JArray(line) })
        }.ToString();

        var settings = Settings(Resolve(settingName));
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, pending);
        handler.EnqueueResponse(HttpStatusCode.OK, AckResponse);
        var logger = new Mock<ILogger>().Object;
        await new SyncProductsTask(new DolibarrHttpClient(new HttpClient(handler), settings, logger), settings, logger,
            GetService<IProductAttributeParser>(), productAttributeService, GetService<IProductService>(),
            GetService<IRepository<AppliedTransferLine>>(), GetService<IStaticCacheManager>(), GetService<IUrlRecordService>(),
            GetService<TaxSettings>()).ExecuteAsync();

        var product = await GetService<IProductService>().GetProductBySkuAsync(parentRef);
        var combination = (await productAttributeService.GetAllProductAttributeCombinationsAsync(product.Id)).Single();

        var orderService = GetService<IOrderService>();
        var order = new Order { OrderGuid = Guid.NewGuid(), CustomOrderNumber = string.Empty, CustomerId = 1, BillingAddressId = 1 };
        await orderService.InsertOrderAsync(order);
        await orderService.InsertOrderItemAsync(new OrderItem
        {
            OrderItemGuid = Guid.NewGuid(), OrderId = order.Id, ProductId = product.Id, Quantity = 1, AttributesXml = combination.AttributesXml
        });

        var pendingPushService = new PendingPushService(settings, logger, GetService<IRepository<PendingPush>>());
        var consumer = new EventConsumer(settings, logger, orderService, pendingPushService,
            GetService<IProductAttributeParser>(), productAttributeService);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(order));
        await act.Should().NotThrowAsync();
        (await pendingPushService.GetPendingPushesByOrderIdAsync(order.Id)).Should().ContainSingle();
    }
}
