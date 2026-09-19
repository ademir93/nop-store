using FluentAssertions;
using FluentMigrator.Runner;
using Moq;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Orders;
using Nop.Data;
using Nop.Plugin.Misc.DolibarrIntegration;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;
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
    private PendingPushService _pendingPushService;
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
        PendingPushTestSchema.EnsureCreated(GetService<IMigrationRunner>());

        _orderService = GetService<IOrderService>();
        _productAttributeParser = GetService<IProductAttributeParser>();
        _productAttributeService = GetService<IProductAttributeService>();
        _pendingPushService = new PendingPushService(ConfiguredSettings, new Mock<ILogger>().Object, GetService<IRepository<PendingPush>>());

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

    private EventConsumer CreateConsumer(DolibarrIntegrationSettings settings, Mock<ILogger> logger = null)
    {
        return new EventConsumer(settings, (logger ?? new Mock<ILogger>()).Object, _orderService, _pendingPushService,
            _productAttributeParser, _productAttributeService);
    }

    [Test]
    public async Task ItLogsWhyAPaidOrderWasNotQueuedWhenUnconfigured()
    {
        var logger = new Mock<ILogger>();
        var consumer = CreateConsumer(new DolibarrIntegrationSettings(), logger);

        await consumer.HandleEventAsync(new OrderPaidEvent(_order));

        logger.Verify(l => l.InformationAsync(
            It.Is<string>(message => message.Contains($"order {_order.Id} not queued") && message.Contains("not configured")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
    }

    [Test]
    public async Task ItLogsAReceivedPaidOrderAndThatItHasNothingToQueue()
    {
        //an order without items, so this test queues nothing that the shared order's tests would trip over
        var logger = new Mock<ILogger>();
        var consumer = CreateConsumer(ConfiguredSettings, logger);

        await consumer.HandleEventAsync(new OrderPaidEvent(_orderWithNoItems));

        logger.Verify(l => l.InformationAsync(
            It.Is<string>(message => message.Contains($"order {_orderWithNoItems.Id} received, 0 order item(s)")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
        logger.Verify(l => l.InformationAsync(
            It.Is<string>(message => message.Contains($"order {_orderWithNoItems.Id} has nothing to queue")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
    }

    [Test]
    public async Task ItLogsTheOrderWhenAnOrderItemCannotBeMappedAndStillThrows()
    {
        var logger = new Mock<ILogger>();
        var consumer = CreateConsumer(ConfiguredSettings, logger);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_orderMissingTheSizeAttribute));

        await act.Should().ThrowAsync<InvalidOperationException>();
        logger.Verify(l => l.ErrorAsync(
            It.Is<string>(message => message.Contains($"order {_orderMissingTheSizeAttribute.Id} could not be queued")),
            It.IsAny<InvalidOperationException>(),
            It.IsAny<Customer>()), Times.Once);
    }

    [Test]
    public async Task ItDoesNotThrowWhenUnconfigured()
    {
        var consumer = CreateConsumer(new DolibarrIntegrationSettings());

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_order));

        await act.Should().NotThrowAsync();
        (await _pendingPushService.GetPendingPushesByOrderIdAsync(_order.Id)).Should().BeEmpty();
    }

    [Test]
    public async Task ItDoesNotThrowWhenDisabled()
    {
        var settings = new DolibarrIntegrationSettings
        {
            Enabled = false,
            Url = "https://dolibarr.example.com/",
            Token = "token",
            SizeAttributeName = "Veličina"
        };
        var consumer = CreateConsumer(settings);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_order));

        await act.Should().NotThrowAsync();
        (await _pendingPushService.GetPendingPushesByOrderIdAsync(_order.Id)).Should().BeEmpty();
    }

    [Test]
    public async Task ItDoesNotThrowWhenUrlIsEmpty()
    {
        var settings = new DolibarrIntegrationSettings
        {
            Enabled = true,
            Url = string.Empty,
            Token = "token",
            SizeAttributeName = "Veličina"
        };
        var consumer = CreateConsumer(settings);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_order));

        await act.Should().NotThrowAsync();
        (await _pendingPushService.GetPendingPushesByOrderIdAsync(_order.Id)).Should().BeEmpty();
    }

    [Test]
    public async Task ItDoesNotThrowWhenUrlHasNoScheme()
    {
        var settings = new DolibarrIntegrationSettings
        {
            Enabled = true,
            Url = "dolibarr.example.com",
            Token = "token",
            SizeAttributeName = "Veličina"
        };
        var consumer = CreateConsumer(settings);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_order));

        await act.Should().NotThrowAsync();
        (await _pendingPushService.GetPendingPushesByOrderIdAsync(_order.Id)).Should().BeEmpty();
    }

    [Test]
    public async Task ItQueuesOnlyTheConfiguredSizeAttributeWhenConfiguredAndMakesNoOutboundCall()
    {
        var settings = new DolibarrIntegrationSettings
        {
            Enabled = true,
            Url = "https://dolibarr.example.com/",
            Token = "token",
            SizeAttributeName = "Veličina"
        };
        var consumer = CreateConsumer(settings);

        await consumer.HandleEventAsync(new OrderPaidEvent(_order));

        var orderItem = (await _orderService.GetOrderItemsAsync(_order.Id)).Single();
        var pendingPushes = await _pendingPushService.GetPendingPushesByOrderIdAsync(_order.Id);

        pendingPushes.Should().ContainSingle();
        var pendingPush = pendingPushes[0];
        pendingPush.OrderItemId.Should().Be(orderItem.Id);
        pendingPush.ProductId.Should().Be(orderItem.ProductId);
        pendingPush.Attribute.Should().Be("Veličina");
        pendingPush.AttributeValue.Should().Be("M");
        pendingPush.Quantity.Should().Be(2);
        pendingPush.State.Should().Be(PendingPushState.Pending);
        pendingPush.MovementType.Should().Be(PendingPushMovementType.Sale);
    }

    [Test]
    public async Task ItQueuesNoAttributePairForALineWithNoAttributes()
    {
        var consumer = CreateConsumer(ConfiguredSettings);

        await consumer.HandleEventAsync(new OrderPaidEvent(_orderWithNoAttributes));

        var pendingPushes = await _pendingPushService.GetPendingPushesByOrderIdAsync(_orderWithNoAttributes.Id);
        pendingPushes.Should().ContainSingle();
        pendingPushes[0].Attribute.Should().BeNull();
        pendingPushes[0].AttributeValue.Should().BeNull();
    }

    [Test]
    public async Task ItFailsLoudlyWhenALineHasAttributesButNoneIsTheConfiguredSizeAttribute()
    {
        var consumer = CreateConsumer(ConfiguredSettings);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_orderMissingTheSizeAttribute));

        await act.Should().ThrowAsync<InvalidOperationException>();
        (await _pendingPushService.GetPendingPushesByOrderIdAsync(_orderMissingTheSizeAttribute.Id)).Should().BeEmpty();
    }

    [Test]
    public async Task ItFailsLoudlyWhenTheConfiguredSizeAttributeMatchesButItsValueCannotBeResolved()
    {
        var consumer = CreateConsumer(ConfiguredSettings);

        Func<Task> act = () => consumer.HandleEventAsync(new OrderPaidEvent(_orderWithAnUnresolvedSizeValue));

        await act.Should().ThrowAsync<InvalidOperationException>();
        (await _pendingPushService.GetPendingPushesByOrderIdAsync(_orderWithAnUnresolvedSizeValue.Id)).Should().BeEmpty();
    }

    [Test]
    public async Task ItQueuesNothingForAnOrderWithNoSellableItems()
    {
        var consumer = CreateConsumer(ConfiguredSettings);

        await consumer.HandleEventAsync(new OrderPaidEvent(_orderWithNoItems));

        (await _pendingPushService.GetPendingPushesByOrderIdAsync(_orderWithNoItems.Id)).Should().BeEmpty();
    }

    [Test]
    public async Task ItQueuesARowPerLineForAMultiLineOrder()
    {
        var consumer = CreateConsumer(ConfiguredSettings);

        await consumer.HandleEventAsync(new OrderPaidEvent(_orderWithMultipleLines));

        var orderItems = (await _orderService.GetOrderItemsAsync(_orderWithMultipleLines.Id)).OrderBy(item => item.Id).ToList();
        var pendingPushes = (await _pendingPushService.GetPendingPushesByOrderIdAsync(_orderWithMultipleLines.Id))
            .OrderBy(pendingPush => pendingPush.OrderItemId).ToList();

        pendingPushes.Should().HaveCount(2);

        pendingPushes[0].OrderItemId.Should().Be(orderItems[0].Id);
        pendingPushes[0].ProductId.Should().Be(orderItems[0].ProductId);
        pendingPushes[0].Attribute.Should().Be("Veličina");
        pendingPushes[0].AttributeValue.Should().Be("M");
        pendingPushes[0].Quantity.Should().Be(3);

        pendingPushes[1].OrderItemId.Should().Be(orderItems[1].Id);
        pendingPushes[1].ProductId.Should().Be(orderItems[1].ProductId);
        pendingPushes[1].Attribute.Should().BeNull();
        pendingPushes[1].AttributeValue.Should().BeNull();
        pendingPushes[1].Quantity.Should().Be(1);
    }
}
