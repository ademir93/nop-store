using System.Net;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Orders;
using Nop.Plugin.Misc.DolibarrIntegration;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using Nop.Services.Catalog;
using Nop.Services.Logging;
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
    private Order _orderWithNoAttributes;
    private Order _orderMissingTheSizeAttribute;
    private Order _orderWithNoItems;
    private Order _orderWithMultipleLines;
    private Order _orderWithAnUnresolvedSizeValue;

    private static readonly DolibarrIntegrationSettings ConfiguredSettings = new()
    {
        Enabled = true,
        Url = "https://dolibarr.example.com/",
        Token = "token",
        SizeAttributeName = "Veličina"
    };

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

        //a product with no attributes at all
        var plainProduct = new Product
        {
            Name = "Dolibarr test tote bag",
            Price = 5,
            Published = true
        };
        await productService.InsertProductAsync(plainProduct);

        _orderWithNoAttributes = new Order
        {
            OrderGuid = Guid.NewGuid(),
            CustomOrderNumber = string.Empty,
            CustomerId = 1,
            BillingAddressId = 1
        };
        await _orderService.InsertOrderAsync(_orderWithNoAttributes);
        await _orderService.InsertOrderItemAsync(new OrderItem
        {
            OrderItemGuid = Guid.NewGuid(),
            OrderId = _orderWithNoAttributes.Id,
            ProductId = plainProduct.Id,
            Quantity = 1,
            AttributesXml = string.Empty
        });

        //a product mapped only to the color attribute - never carries the configured size attribute
        var colorOnlyMapping = new ProductAttributeMapping
        {
            ProductId = plainProduct.Id,
            ProductAttributeId = colorAttribute.Id,
            AttributeControlTypeId = (int)AttributeControlType.DropdownList
        };
        await _productAttributeService.InsertProductAttributeMappingAsync(colorOnlyMapping);

        var colorOnlyValue = new ProductAttributeValue
        {
            ProductAttributeMappingId = colorOnlyMapping.Id,
            Name = "Blue",
            AttributeValueTypeId = (int)AttributeValueType.Simple
        };
        await _productAttributeService.InsertProductAttributeValueAsync(colorOnlyValue);

        var missingSizeAttributesXml = _productAttributeParser.AddProductAttribute(string.Empty, colorOnlyMapping, colorOnlyValue.Id.ToString());

        _orderMissingTheSizeAttribute = new Order
        {
            OrderGuid = Guid.NewGuid(),
            CustomOrderNumber = string.Empty,
            CustomerId = 1,
            BillingAddressId = 1
        };
        await _orderService.InsertOrderAsync(_orderMissingTheSizeAttribute);
        await _orderService.InsertOrderItemAsync(new OrderItem
        {
            OrderItemGuid = Guid.NewGuid(),
            OrderId = _orderMissingTheSizeAttribute.Id,
            ProductId = plainProduct.Id,
            Quantity = 1,
            AttributesXml = missingSizeAttributesXml
        });

        //an order with no order items at all
        _orderWithNoItems = new Order
        {
            OrderGuid = Guid.NewGuid(),
            CustomOrderNumber = string.Empty,
            CustomerId = 1,
            BillingAddressId = 1
        };
        await _orderService.InsertOrderAsync(_orderWithNoItems);

        //a multi-line order: one size-only line, one line with no attributes
        var sizeOnlyAttributesXml = _productAttributeParser.AddProductAttribute(string.Empty, sizeMapping, sizeValue.Id.ToString());

        _orderWithMultipleLines = new Order
        {
            OrderGuid = Guid.NewGuid(),
            CustomOrderNumber = string.Empty,
            CustomerId = 1,
            BillingAddressId = 1
        };
        await _orderService.InsertOrderAsync(_orderWithMultipleLines);
        await _orderService.InsertOrderItemAsync(new OrderItem
        {
            OrderItemGuid = Guid.NewGuid(),
            OrderId = _orderWithMultipleLines.Id,
            ProductId = product.Id,
            Quantity = 3,
            AttributesXml = sizeOnlyAttributesXml
        });
        await _orderService.InsertOrderItemAsync(new OrderItem
        {
            OrderItemGuid = Guid.NewGuid(),
            OrderId = _orderWithMultipleLines.Id,
            ProductId = plainProduct.Id,
            Quantity = 1,
            AttributesXml = string.Empty
        });

        //an order item whose attributes XML selects the configured size attribute, but that value has
        //since been removed from the catalog - the attribute name resolves, the value does not
        var unresolvedValueMapping = new ProductAttributeMapping
        {
            ProductId = plainProduct.Id,
            ProductAttributeId = sizeAttribute.Id,
            AttributeControlTypeId = (int)AttributeControlType.DropdownList
        };
        await _productAttributeService.InsertProductAttributeMappingAsync(unresolvedValueMapping);

        var unresolvedValue = new ProductAttributeValue
        {
            ProductAttributeMappingId = unresolvedValueMapping.Id,
            Name = "L",
            AttributeValueTypeId = (int)AttributeValueType.Simple
        };
        await _productAttributeService.InsertProductAttributeValueAsync(unresolvedValue);

        var unresolvedValueAttributesXml = _productAttributeParser.AddProductAttribute(string.Empty, unresolvedValueMapping, unresolvedValue.Id.ToString());
        await _productAttributeService.DeleteProductAttributeValueAsync(unresolvedValue);

        _orderWithAnUnresolvedSizeValue = new Order
        {
            OrderGuid = Guid.NewGuid(),
            CustomOrderNumber = string.Empty,
            CustomerId = 1,
            BillingAddressId = 1
        };
        await _orderService.InsertOrderAsync(_orderWithAnUnresolvedSizeValue);
        await _orderService.InsertOrderItemAsync(new OrderItem
        {
            OrderItemGuid = Guid.NewGuid(),
            OrderId = _orderWithAnUnresolvedSizeValue.Id,
            ProductId = plainProduct.Id,
            Quantity = 1,
            AttributesXml = unresolvedValueAttributesXml
        });
    }

    private EventConsumer CreateConsumer(DolibarrIntegrationSettings settings, FakeHttpMessageHandler handler)
    {
        var dolibarrHttpClient = new DolibarrHttpClient(new HttpClient(handler), settings, new Mock<ILogger>().Object);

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

        var orderItem = (await _orderService.GetOrderItemsAsync(_order.Id)).Single();

        var body = JObject.Parse(request.Body);
        JToken.DeepEquals(body, JObject.Parse($$"""
            {
              "orderid": {{_order.Id}},
              "items": [
                { "productid": {{orderItem.ProductId}}, "attribute": "Veličina", "attributeValue": "M", "quantity": 2 }
              ]
            }
            """)).Should().BeTrue();
    }

    [Test]
    public async Task ItSendsNoAttributePairForALineWithNoAttributes()
    {
        var handler = new FakeHttpMessageHandler();
        var consumer = CreateConsumer(ConfiguredSettings, handler);

        await consumer.HandleEventAsync(new OrderPaidEvent(_orderWithNoAttributes));

        handler.Requests.Should().HaveCount(1);
        var body = JObject.Parse(handler.Requests[0].Body);
        var item = (JObject)body["items"]![0];
        item.Property("attribute").Should().BeNull();
        item.Property("attributeValue").Should().BeNull();
    }

    [Test]
    public async Task ItFailsLoudlyWhenALineHasAttributesButNoneIsTheConfiguredSizeAttribute()
    {
        var handler = new FakeHttpMessageHandler();
        var consumer = CreateConsumer(ConfiguredSettings, handler);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_orderMissingTheSizeAttribute));

        await act.Should().ThrowAsync<InvalidOperationException>();
        handler.Requests.Should().BeEmpty();
    }

    [Test]
    public async Task ItFailsLoudlyWhenTheConfiguredSizeAttributeMatchesButItsValueCannotBeResolved()
    {
        var handler = new FakeHttpMessageHandler();
        var consumer = CreateConsumer(ConfiguredSettings, handler);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_orderWithAnUnresolvedSizeValue));

        await act.Should().ThrowAsync<InvalidOperationException>();
        handler.Requests.Should().BeEmpty();
    }

    [Test]
    public async Task ItSendsNothingForAnOrderWithNoSellableItems()
    {
        var handler = new FakeHttpMessageHandler();
        var consumer = CreateConsumer(ConfiguredSettings, handler);

        await consumer.HandleEventAsync(new OrderPaidEvent(_orderWithNoItems));

        handler.Requests.Should().BeEmpty();
    }

    [Test]
    public async Task ItSendsTheFullOutboundBodyForAMultiLineOrder()
    {
        var handler = new FakeHttpMessageHandler();
        var consumer = CreateConsumer(ConfiguredSettings, handler);

        await consumer.HandleEventAsync(new OrderPaidEvent(_orderWithMultipleLines));

        handler.Requests.Should().HaveCount(1);
        var body = JObject.Parse(handler.Requests[0].Body);

        var orderItems = (await _orderService.GetOrderItemsAsync(_orderWithMultipleLines.Id)).OrderBy(item => item.Id).ToList();

        JToken.DeepEquals(body, JObject.Parse($$"""
            {
              "orderid": {{_orderWithMultipleLines.Id}},
              "items": [
                { "productid": {{orderItems[0].ProductId}}, "attribute": "Veličina", "attributeValue": "M", "quantity": 3 },
                { "productid": {{orderItems[1].ProductId}}, "quantity": 1 }
              ]
            }
            """)).Should().BeTrue();
    }
}
