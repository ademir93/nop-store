using System.Net;
using FluentAssertions;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Orders;
using Nop.Plugin.Misc.DolibarrIntegration;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using Nop.Services.Catalog;
using Nop.Services.Orders;
using Nop.Tests.Nop.Services.Tests;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.DolibarrIntegration;

[TestFixture]
public class EventConsumerTests : ServiceTest
{
    private IOrderService _orderService;
    private IProductAttributeParser _productAttributeParser;
    private IProductAttributeService _productAttributeService;

    private Order _order;

    [OneTimeSetUp]
    public async Task SetUpAsync()
    {
        _orderService = GetService<IOrderService>();
        _productAttributeParser = GetService<IProductAttributeParser>();
        _productAttributeService = GetService<IProductAttributeService>();

        var productService = GetService<IProductService>();

        var product = new Product
        {
            Name = "Dolibarr test jeans",
            Price = 10,
            Published = true
        };
        await productService.InsertProductAsync(product);

        var sizeAttribute = new ProductAttribute { Name = "Veličina" };
        await _productAttributeService.InsertProductAttributeAsync(sizeAttribute);

        var colorAttribute = new ProductAttribute { Name = "Boja" };
        await _productAttributeService.InsertProductAttributeAsync(colorAttribute);

        var sizeMapping = new ProductAttributeMapping
        {
            ProductId = product.Id,
            ProductAttributeId = sizeAttribute.Id,
            AttributeControlTypeId = (int)AttributeControlType.DropdownList
        };
        await _productAttributeService.InsertProductAttributeMappingAsync(sizeMapping);

        var colorMapping = new ProductAttributeMapping
        {
            ProductId = product.Id,
            ProductAttributeId = colorAttribute.Id,
            AttributeControlTypeId = (int)AttributeControlType.DropdownList
        };
        await _productAttributeService.InsertProductAttributeMappingAsync(colorMapping);

        var sizeValue = new ProductAttributeValue
        {
            ProductAttributeMappingId = sizeMapping.Id,
            Name = "M",
            AttributeValueTypeId = (int)AttributeValueType.Simple
        };
        await _productAttributeService.InsertProductAttributeValueAsync(sizeValue);

        var colorValue = new ProductAttributeValue
        {
            ProductAttributeMappingId = colorMapping.Id,
            Name = "Red",
            AttributeValueTypeId = (int)AttributeValueType.Simple
        };
        await _productAttributeService.InsertProductAttributeValueAsync(colorValue);

        var attributesXml = string.Empty;
        attributesXml = _productAttributeParser.AddProductAttribute(attributesXml, colorMapping, colorValue.Id.ToString());
        attributesXml = _productAttributeParser.AddProductAttribute(attributesXml, sizeMapping, sizeValue.Id.ToString());

        _order = new Order
        {
            OrderGuid = Guid.NewGuid(),
            CustomOrderNumber = string.Empty,
            CustomerId = 1,
            BillingAddressId = 1
        };
        await _orderService.InsertOrderAsync(_order);

        await _orderService.InsertOrderItemAsync(new OrderItem
        {
            OrderItemGuid = Guid.NewGuid(),
            OrderId = _order.Id,
            ProductId = product.Id,
            Quantity = 2,
            AttributesXml = attributesXml
        });
    }

    private EventConsumer CreateConsumer(DolibarrIntegrationSettings settings, FakeHttpMessageHandler handler)
    {
        var dolibarrHttpClient = new DolibarrHttpClient(new HttpClient(handler), settings);

        return new EventConsumer(dolibarrHttpClient, settings, _orderService, _productAttributeParser, _productAttributeService);
    }

    [Test]
    public async Task ItDoesNotThrowWhenUnconfigured()
    {
        var handler = new FakeHttpMessageHandler();
        var consumer = CreateConsumer(new DolibarrIntegrationSettings(), handler);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_order));

        await act.Should().NotThrowAsync();
        handler.Requests.Should().BeEmpty();
    }

    [Test]
    public async Task ItDoesNotThrowWhenDisabled()
    {
        var handler = new FakeHttpMessageHandler();
        var settings = new DolibarrIntegrationSettings
        {
            Enabled = false,
            Url = "https://dolibarr.example.com/",
            Token = "token",
            SizeAttributeName = "Veličina"
        };
        var consumer = CreateConsumer(settings, handler);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_order));

        await act.Should().NotThrowAsync();
        handler.Requests.Should().BeEmpty();
    }

    [Test]
    public async Task ItDoesNotThrowWhenUrlIsEmpty()
    {
        var handler = new FakeHttpMessageHandler();
        var settings = new DolibarrIntegrationSettings
        {
            Enabled = true,
            Url = string.Empty,
            Token = "token",
            SizeAttributeName = "Veličina"
        };
        var consumer = CreateConsumer(settings, handler);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_order));

        await act.Should().NotThrowAsync();
        handler.Requests.Should().BeEmpty();
    }

    [Test]
    public async Task ItDoesNotThrowWhenUrlHasNoScheme()
    {
        var handler = new FakeHttpMessageHandler();
        var settings = new DolibarrIntegrationSettings
        {
            Enabled = true,
            Url = "dolibarr.example.com",
            Token = "token",
            SizeAttributeName = "Veličina"
        };
        var consumer = CreateConsumer(settings, handler);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_order));

        await act.Should().NotThrowAsync();
        handler.Requests.Should().BeEmpty();
    }

    [Test]
    public async Task ItSendsOnlyTheConfiguredSizeAttributeWhenConfigured()
    {
        var handler = new FakeHttpMessageHandler();
        var settings = new DolibarrIntegrationSettings
        {
            Enabled = true,
            Url = "https://dolibarr.example.com/",
            Token = "token",
            SizeAttributeName = "Veličina"
        };
        var consumer = CreateConsumer(settings, handler);

        await consumer.HandleEventAsync(new OrderPaidEvent(_order));

        handler.Requests.Should().HaveCount(1);
        var request = handler.Requests[0];
        request.Uri.AbsoluteUri.Should().Be("https://dolibarr.example.com/api/index.php/nopcommerce/order_completed");
        request.Body.Should().Contain("\"Veličina\"").And.Contain("\"M\"");
        request.Body.Should().NotContain("Boja").And.NotContain("Red");
    }
}
