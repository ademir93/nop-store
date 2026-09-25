using System.Net;
using System.Text;
using FluentAssertions;
using FluentMigrator.Runner;
using Moq;
using Newtonsoft.Json.Linq;
using Nop.Core.Caching;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Tax;
using Nop.Data;
using Nop.Plugin.Misc.DolibarrIntegration;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using Nop.Services.Catalog;
using Nop.Services.Logging;
using Nop.Services.Seo;
using Nop.Tests.Nop.Services.Tests;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.DolibarrIntegration;

[TestFixture]
public class SyncProductsTaskTests : ServiceTest
{
    private const string SizeAttribute = "Veličina";
    private const string AckResponse = "{\"transfer_id\":1,\"ref\":\"T\",\"status\":2,\"sync_flag\":true,\"already_synced\":false,\"message\":\"ok\"}";

    private IProductService _productService;
    private IProductAttributeService _productAttributeService;

    [OneTimeSetUp]
    public void SetUpFixture()
    {
        PendingPushTestSchema.EnsureCreated(GetService<IMigrationRunner>());
        _productService = GetService<IProductService>();
        _productAttributeService = GetService<IProductAttributeService>();
    }

    private static DolibarrIntegrationSettings ConfiguredSettings() => new()
    {
        Enabled = true,
        Url = "https://dolibarr.example.com/",
        Token = "token",
        WarehouseId = 1,
        SizeAttributeName = SizeAttribute
    };

    private static SyncProductsTask CreateTask(FakeHttpMessageHandler handler, DolibarrIntegrationSettings settings = null)
    {
        settings ??= ConfiguredSettings();
        var logger = new Mock<ILogger>();

        return new SyncProductsTask(new DolibarrHttpClient(new HttpClient(handler), settings, logger.Object),
            settings,
            logger.Object,
            GetService<IProductAttributeParser>(),
            GetService<IProductAttributeService>(),
            GetService<IProductService>(),
            GetService<IRepository<AppliedTransferLine>>(),
            GetService<IStaticCacheManager>(),
            GetService<IUrlRecordService>(),
            GetService<TaxSettings>());
    }

    private static int _nextId = 700000;

    private static int NextId() => Interlocked.Increment(ref _nextId);

    private static JObject VariantLine(int lineId, string parentRef, string size, int qty, int? nopProductId = null, string attribute = SizeAttribute) => new()
    {
        ["line_id"] = lineId,
        ["product_id"] = lineId,
        ["ref"] = $"{parentRef}_{size}",
        ["label"] = $"Jeans {size}",
        ["price"] = 49.9,
        ["price_ttc"] = 59.88,
        ["weight"] = 0.5,
        ["weight_units"] = 0,
        ["is_variant"] = true,
        ["parent"] = new JObject { ["product_id"] = 1, ["ref"] = parentRef, ["label"] = "Jeans black" },
        ["attributes"] = new JArray(new JObject
        {
            ["attribute_ref"] = "VELICINA",
            ["attribute_label"] = attribute,
            ["value_ref"] = size,
            ["value_label"] = size
        }),
        //Dolibarr sends quantities as decimals
        ["qty"] = new JValue((double)qty),
        ["nop_product_id"] = nopProductId,
        ["sync_flag"] = false
    };

    private static JObject SimpleLine(int lineId, string productRef, int qty) => new()
    {
        ["line_id"] = lineId,
        ["product_id"] = lineId,
        ["ref"] = productRef,
        ["label"] = "Belt",
        ["price"] = 10,
        ["price_ttc"] = 12,
        ["weight"] = 0.2,
        ["weight_units"] = 0,
        ["is_variant"] = false,
        ["attributes"] = new JArray(),
        ["qty"] = new JValue((double)qty),
        ["sync_flag"] = false
    };

    private static string Pending(params (int TransferId, JObject[] Lines)[] transfers) => new JObject
    {
        ["webshop_warehouse_id"] = 9,
        ["count"] = transfers.Length,
        ["transfers"] = new JArray(transfers.Select(transfer => new JObject
        {
            ["transfer_id"] = transfer.TransferId,
            ["ref"] = $"NOP-{transfer.TransferId}",
            ["status"] = 1,
            ["pull_token"] = $"token-{transfer.TransferId}",
            ["lines"] = new JArray(transfer.Lines)
        }))
    }.ToString();

    private static JObject AckBody(FakeHttpMessageHandler handler, int transferId)
    {
        var request = handler.Requests.Last(r => r.Method == HttpMethod.Post && r.Uri.AbsolutePath.EndsWith($"/transfers/{transferId}/ack"));

        return JObject.Parse(request.Body);
    }

    private async Task<Product> ProductBySkuAsync(string sku) => await _productService.GetProductBySkuAsync(sku);

    private async Task<ProductAttributeCombination> CombinationAsync(Product product, string size)
    {
        var combinations = await _productAttributeService.GetAllProductAttributeCombinationsAsync(product.Id);

        return combinations.SingleOrDefault(combination => combination.Sku == $"{product.Sku}_{size}");
    }

    [Test]
    public async Task ItCreatesAnUnpublishedProductWithTheSizeCombinationAndAcknowledgesIt()
    {
        var parentRef = $"jeans-{NextId()}";
        var lineId = NextId();
        var transferId = NextId();
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, Pending((transferId, [VariantLine(lineId, parentRef, "M", 50)])));
        handler.EnqueueResponse(HttpStatusCode.OK, AckResponse);

        await CreateTask(handler).ExecuteAsync();

        var product = await ProductBySkuAsync(parentRef);
        product.Should().NotBeNull();
        product.Published.Should().BeFalse();
        product.Name.Should().Be("Jeans black");
        product.ManageInventoryMethod.Should().Be(ManageInventoryMethod.ManageStockByAttributes);
        product.WarehouseId.Should().Be(1);

        var mappings = await _productAttributeService.GetProductAttributeMappingsByProductIdAsync(product.Id);
        var attribute = await _productAttributeService.GetProductAttributeByIdAsync(mappings.Single().ProductAttributeId);
        attribute.Name.Should().Be(SizeAttribute);

        var combination = await CombinationAsync(product, "M");
        combination.StockQuantity.Should().Be(50);

        var ack = AckBody(handler, transferId);
        ack["pull_token"]!.Value<string>().Should().Be($"token-{transferId}");
        ack["success"]!.Value<bool>().Should().BeTrue();
        ack["lines"]![0]!["line_id"]!.Value<int>().Should().Be(lineId);
        ack["lines"]![0]!["nop_product_id"]!.Value<int>().Should().Be(product.Id);
        ack["lines"]![0]!["nop_combination_id"]!.Value<int>().Should().Be(combination.Id);
    }

    [Test]
    public async Task ItAddsLaterTransfersOfTheSameParentToTheSameProduct()
    {
        var parentRef = $"jeans-{NextId()}";
        var first = NextId();
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, Pending((first, [VariantLine(NextId(), parentRef, "M", 5)])));
        handler.EnqueueResponse(HttpStatusCode.OK, AckResponse);
        await CreateTask(handler).ExecuteAsync();

        var second = NextId();
        handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, Pending((second, [VariantLine(NextId(), parentRef, "M", 3), VariantLine(NextId(), parentRef, "L", 4)])));
        handler.EnqueueResponse(HttpStatusCode.OK, AckResponse);
        await CreateTask(handler).ExecuteAsync();

        var product = await ProductBySkuAsync(parentRef);
        (await CombinationAsync(product, "M")).StockQuantity.Should().Be(8);
        (await CombinationAsync(product, "L")).StockQuantity.Should().Be(4);
        (await _productAttributeService.GetProductAttributeMappingsByProductIdAsync(product.Id)).Should().ContainSingle();
    }

    [Test]
    public async Task ItNeverAddsTheSameLineTwiceWhenTheAcknowledgementWasLost()
    {
        var parentRef = $"jeans-{NextId()}";
        var lineId = NextId();
        var transferId = NextId();
        var line = VariantLine(lineId, parentRef, "S", 6);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, Pending((transferId, [line])));
        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");
        await CreateTask(handler).ExecuteAsync();

        //Dolibarr never saw the acknowledgement, so it offers the same transfer again
        handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, Pending((transferId, [line])));
        handler.EnqueueResponse(HttpStatusCode.OK, AckResponse);
        await CreateTask(handler).ExecuteAsync();

        var product = await ProductBySkuAsync(parentRef);
        var combination = await CombinationAsync(product, "S");
        combination.StockQuantity.Should().Be(6);

        var ack = AckBody(handler, transferId);
        ack["success"]!.Value<bool>().Should().BeTrue();
        ack["lines"]![0]!["nop_product_id"]!.Value<int>().Should().Be(product.Id);
        ack["lines"]![0]!["nop_combination_id"]!.Value<int>().Should().Be(combination.Id);
    }

    [Test]
    public async Task ItAppliesNothingOfATransferWithAFailingLineAndReportsTheFailure()
    {
        var parentRef = $"jeans-{NextId()}";
        var failingLineId = NextId();
        var transferId = NextId();
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, Pending((transferId, [VariantLine(NextId(), parentRef, "M", 2), VariantLine(failingLineId, parentRef, "L", 0)])));
        handler.EnqueueResponse(HttpStatusCode.OK, AckResponse);

        await CreateTask(handler).ExecuteAsync();

        (await ProductBySkuAsync(parentRef)).Should().BeNull("a malformed line is refused before anything is written");

        var ack = AckBody(handler, transferId);
        ack["success"]!.Value<bool>().Should().BeFalse();
        ack["error"]!.Value<string>().Should().Contain($"Line {failingLineId}");
        ack["lines"]!.Should().ContainSingle();
        ack["lines"]![0]!["line_id"]!.Value<int>().Should().Be(failingLineId);
        ack["lines"]![0]!["nop_product_id"]!.Type.Should().Be(JTokenType.Null);
    }

    [Test]
    public async Task ItCreatesANewProductWhenTheKnownOneWasDeleted()
    {
        var parentRef = $"jeans-{NextId()}";
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, Pending((NextId(), [VariantLine(NextId(), parentRef, "M", 1)])));
        handler.EnqueueResponse(HttpStatusCode.OK, AckResponse);
        await CreateTask(handler).ExecuteAsync();

        var deleted = await ProductBySkuAsync(parentRef);
        await _productService.DeleteProductAsync(deleted);

        handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, Pending((NextId(), [VariantLine(NextId(), parentRef, "M", 2, deleted.Id)])));
        handler.EnqueueResponse(HttpStatusCode.OK, AckResponse);
        await CreateTask(handler).ExecuteAsync();

        var product = await ProductBySkuAsync(parentRef);
        product.Id.Should().NotBe(deleted.Id);
        (await CombinationAsync(product, "M")).StockQuantity.Should().Be(2);
    }

    [Test]
    public async Task ItAddsTheStockOfAProductWithoutAttributes()
    {
        var productRef = $"belt-{NextId()}";
        for (var run = 0; run < 2; run++)
        {
            var handler = new FakeHttpMessageHandler();
            handler.EnqueueResponse(HttpStatusCode.OK, Pending((NextId(), [SimpleLine(NextId(), productRef, 3)])));
            handler.EnqueueResponse(HttpStatusCode.OK, AckResponse);
            await CreateTask(handler).ExecuteAsync();
        }

        var product = await ProductBySkuAsync(productRef);
        product.Published.Should().BeFalse();
        product.ManageInventoryMethod.Should().Be(ManageInventoryMethod.ManageStock);
        product.StockQuantity.Should().Be(6);
    }

    [Test]
    public async Task ItMatchesTheAttributeNameWhateverItsUnicodeForm()
    {
        var parentRef = $"jeans-{NextId()}";
        var decomposed = SizeAttribute.Normalize(NormalizationForm.FormD);
        decomposed.Should().NotBe(SizeAttribute);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, Pending((NextId(), [VariantLine(NextId(), parentRef, "M", 1), VariantLine(NextId(), parentRef, "L", 1, attribute: decomposed)])));
        handler.EnqueueResponse(HttpStatusCode.OK, AckResponse);
        await CreateTask(handler).ExecuteAsync();

        var product = await ProductBySkuAsync(parentRef);
        (await _productAttributeService.GetProductAttributeMappingsByProductIdAsync(product.Id)).Should().ContainSingle();
        (await _productAttributeService.GetAllProductAttributesAsync()).Count(attribute => attribute.Name.Normalize() == SizeAttribute).Should().Be(1);
    }

    [Test]
    public async Task ItDoesNotCallDolibarrWhenTheWarehouseIsNotConfigured()
    {
        var settings = ConfiguredSettings();
        settings.WarehouseId = 0;
        var handler = new FakeHttpMessageHandler();

        await CreateTask(handler, settings).ExecuteAsync();

        handler.Requests.Should().BeEmpty();
    }
}
