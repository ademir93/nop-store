using FluentAssertions;
using FluentMigrator.Runner;
using Moq;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Events;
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
public class ReversalEventConsumerTests : ServiceTest
{
    private IOrderService _orderService;
    private IReturnRequestService _returnRequestService;
    private PendingPushService _pendingPushService;

    private static readonly DolibarrIntegrationSettings ConfiguredSettings = new()
    {
        Enabled = true,
        Url = "https://dolibarr.example.com/",
        Token = "token"
    };

    [OneTimeSetUp]
    public void SetUp()
    {
        PendingPushTestSchema.EnsureCreated(GetService<IMigrationRunner>());

        _orderService = GetService<IOrderService>();
        _returnRequestService = GetService<IReturnRequestService>();
        _pendingPushService = new PendingPushService(ConfiguredSettings, new Mock<ILogger>().Object, GetService<IRepository<PendingPush>>());
    }

    private ReversalEventConsumer CreateConsumer(DolibarrIntegrationSettings settings = null, Mock<ILogger> logger = null)
    {
        return new ReversalEventConsumer(settings ?? ConfiguredSettings, (logger ?? new Mock<ILogger>()).Object, _orderService, _pendingPushService);
    }

    private async Task<(Order Order, OrderItem Item)> InsertPaidOrderWithOneItemAsync(int quantity = 2)
    {
        var product = new Product { Name = "Dolibarr reversal test jeans", Price = 10, Published = true };
        await GetService<IProductService>().InsertProductAsync(product);

        var order = new Order
        {
            OrderGuid = Guid.NewGuid(),
            CustomOrderNumber = string.Empty,
            CustomerId = 1,
            BillingAddressId = 1,
            OrderTotal = 100m,
            RefundedAmount = 0m,
            PaymentStatusId = (int)PaymentStatus.Paid
        };
        await _orderService.InsertOrderAsync(order);

        var orderItem = new OrderItem
        {
            OrderItemGuid = Guid.NewGuid(),
            OrderId = order.Id,
            ProductId = product.Id,
            Quantity = quantity,
            AttributesXml = string.Empty
        };
        await _orderService.InsertOrderItemAsync(orderItem);

        return (order, orderItem);
    }

    #region Cancellation

    [Test]
    public async Task ItQueuesAReversalWhenAPaidOrderIsCancelled()
    {
        var (order, orderItem) = await InsertPaidOrderWithOneItemAsync(quantity: 3);
        order.OrderStatusId = (int)OrderStatus.Cancelled;
        var consumer = CreateConsumer();

        await consumer.HandleEventAsync(new OrderStatusChangedEvent(order, OrderStatus.Processing));

        var pendingPushes = await GetService<IRepository<PendingPush>>().GetAllAsync(
            query => query.Where(p => p.OrderId == order.Id), null);

        pendingPushes.Should().ContainSingle();
        pendingPushes[0].OrderItemId.Should().Be(orderItem.Id);
        pendingPushes[0].ProductId.Should().Be(orderItem.ProductId);
        pendingPushes[0].Quantity.Should().Be(3);
        pendingPushes[0].MovementType.Should().Be(PendingPushMovementType.Reversal);
        pendingPushes[0].ReversalId.Should().Be($"CANCEL-{order.Id}");
        pendingPushes[0].State.Should().Be(PendingPushState.Pending);
    }

    [Test]
    public async Task ItQueuesNothingWhenAnUnpaidOrderIsCancelled()
    {
        var (order, _) = await InsertPaidOrderWithOneItemAsync();
        order.PaymentStatusId = (int)PaymentStatus.Pending;
        order.OrderStatusId = (int)OrderStatus.Cancelled;
        var consumer = CreateConsumer();

        await consumer.HandleEventAsync(new OrderStatusChangedEvent(order, OrderStatus.Pending));

        (await _pendingPushService.HasReversalAsync(order.Id, $"CANCEL-{order.Id}")).Should().BeFalse();
    }

    [Test]
    public async Task ItQueuesNothingForAStatusChangeThatIsNotACancellation()
    {
        var (order, _) = await InsertPaidOrderWithOneItemAsync();
        order.OrderStatusId = (int)OrderStatus.Processing;
        var consumer = CreateConsumer();

        await consumer.HandleEventAsync(new OrderStatusChangedEvent(order, OrderStatus.Pending));

        (await _pendingPushService.HasReversalAsync(order.Id, $"CANCEL-{order.Id}")).Should().BeFalse();
    }

    [Test]
    public async Task ItDoesNotQueueACancellationReversalTwice()
    {
        var (order, _) = await InsertPaidOrderWithOneItemAsync();
        order.OrderStatusId = (int)OrderStatus.Cancelled;
        var consumer = CreateConsumer();

        await consumer.HandleEventAsync(new OrderStatusChangedEvent(order, OrderStatus.Processing));
        await consumer.HandleEventAsync(new OrderStatusChangedEvent(order, OrderStatus.Processing));

        var pendingPushes = await GetService<IRepository<PendingPush>>().GetAllAsync(
            query => query.Where(p => p.OrderId == order.Id), null);
        pendingPushes.Should().ContainSingle();
    }

    [Test]
    public async Task ItDoesNotThrowWhenUnconfiguredForACancellation()
    {
        var (order, _) = await InsertPaidOrderWithOneItemAsync();
        order.OrderStatusId = (int)OrderStatus.Cancelled;
        var consumer = CreateConsumer(new DolibarrIntegrationSettings());

        Func<Task> act = () => consumer.HandleEventAsync(new OrderStatusChangedEvent(order, OrderStatus.Processing));

        await act.Should().NotThrowAsync();
        (await _pendingPushService.HasReversalAsync(order.Id, $"CANCEL-{order.Id}")).Should().BeFalse();
    }

    #endregion

    #region Refund

    [Test]
    public async Task ItQueuesAReversalWhenAnOrderIsFullyRefunded()
    {
        var (order, orderItem) = await InsertPaidOrderWithOneItemAsync(quantity: 4);
        order.RefundedAmount = order.OrderTotal;
        var consumer = CreateConsumer();

        await consumer.HandleEventAsync(new OrderRefundedEvent(order, order.OrderTotal));

        var pendingPushes = await GetService<IRepository<PendingPush>>().GetAllAsync(
            query => query.Where(p => p.OrderId == order.Id), null);

        pendingPushes.Should().ContainSingle();
        pendingPushes[0].OrderItemId.Should().Be(orderItem.Id);
        pendingPushes[0].Quantity.Should().Be(4);
        pendingPushes[0].MovementType.Should().Be(PendingPushMovementType.Reversal);
        pendingPushes[0].ReversalId.Should().Be($"REFUND-{order.Id}");
    }

    [Test]
    public async Task ItQueuesNothingForAPartialRefund()
    {
        var (order, _) = await InsertPaidOrderWithOneItemAsync();
        order.RefundedAmount = order.OrderTotal - 1m;
        var consumer = CreateConsumer();

        await consumer.HandleEventAsync(new OrderRefundedEvent(order, order.OrderTotal - 1m));

        (await _pendingPushService.HasReversalAsync(order.Id, $"REFUND-{order.Id}")).Should().BeFalse();
    }

    [Test]
    public async Task ItLogsWhyAPartialRefundWasIgnored()
    {
        var (order, _) = await InsertPaidOrderWithOneItemAsync();
        order.RefundedAmount = order.OrderTotal - 1m;
        var logger = new Mock<ILogger>();
        var consumer = CreateConsumer(logger: logger);

        await consumer.HandleEventAsync(new OrderRefundedEvent(order, order.OrderTotal - 1m));

        logger.Verify(l => l.InformationAsync(
            It.Is<string>(message => message.Contains($"order {order.Id} partial refund ignored")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
    }

    [Test]
    public async Task ItLogsAQueuedFullRefundReversalAndARepeatOfIt()
    {
        var (order, _) = await InsertPaidOrderWithOneItemAsync();
        order.RefundedAmount = order.OrderTotal;
        var logger = new Mock<ILogger>();
        var consumer = CreateConsumer(logger: logger);

        await consumer.HandleEventAsync(new OrderRefundedEvent(order, order.OrderTotal));
        await consumer.HandleEventAsync(new OrderRefundedEvent(order, decimal.Zero));

        logger.Verify(l => l.InformationAsync(
            It.Is<string>(message => message.Contains($"REFUND-{order.Id}") && message.Contains("queuing 1 line(s)")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
        logger.Verify(l => l.InformationAsync(
            It.Is<string>(message => message.Contains($"already has reversal REFUND-{order.Id} queued")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
    }

    [Test]
    public async Task ItDoesNotQueueAFullRefundReversalTwice()
    {
        var (order, _) = await InsertPaidOrderWithOneItemAsync();
        order.RefundedAmount = order.OrderTotal;
        var consumer = CreateConsumer();

        await consumer.HandleEventAsync(new OrderRefundedEvent(order, order.OrderTotal));
        await consumer.HandleEventAsync(new OrderRefundedEvent(order, decimal.Zero));

        var pendingPushes = await GetService<IRepository<PendingPush>>().GetAllAsync(
            query => query.Where(p => p.OrderId == order.Id), null);
        pendingPushes.Should().ContainSingle();
    }

    [Test]
    public async Task ItOnlyClaimsTheOutstandingQuantityWhenAnEarlierReturnAlreadyReversedPartOfTheLine()
    {
        var (order, orderItem) = await InsertPaidOrderWithOneItemAsync(quantity: 5);

        //stand in for an earlier, already-delivered return-request reversal that already put 2 of the
        //5 units back
        await _pendingPushService.InsertPendingPushesAsync([new PendingPush
        {
            OrderItemId = orderItem.Id,
            OrderId = order.Id,
            MovementType = PendingPushMovementType.Reversal,
            ReversalId = "RETURN-999",
            Quantity = 2,
            ProductId = orderItem.ProductId,
            State = PendingPushState.Sent,
            CreatedOnUtc = DateTime.UtcNow
        }]);

        order.OrderStatusId = (int)OrderStatus.Cancelled;
        var consumer = CreateConsumer();

        await consumer.HandleEventAsync(new OrderStatusChangedEvent(order, OrderStatus.Processing));

        var cancelPush = (await GetService<IRepository<PendingPush>>().GetAllAsync(
            query => query.Where(p => p.OrderId == order.Id && p.ReversalId == $"CANCEL-{order.Id}"), null)).Single();
        cancelPush.Quantity.Should().Be(3);
    }

    [Test]
    public async Task ItQueuesNothingWhenAnEarlierReversalAlreadyClaimedTheWholeLine()
    {
        var (order, orderItem) = await InsertPaidOrderWithOneItemAsync(quantity: 2);

        await _pendingPushService.InsertPendingPushesAsync([new PendingPush
        {
            OrderItemId = orderItem.Id,
            OrderId = order.Id,
            MovementType = PendingPushMovementType.Reversal,
            ReversalId = "RETURN-998",
            Quantity = 2,
            ProductId = orderItem.ProductId,
            State = PendingPushState.Sent,
            CreatedOnUtc = DateTime.UtcNow
        }]);

        order.OrderStatusId = (int)OrderStatus.Cancelled;
        var consumer = CreateConsumer();

        await consumer.HandleEventAsync(new OrderStatusChangedEvent(order, OrderStatus.Processing));

        (await _pendingPushService.HasReversalAsync(order.Id, $"CANCEL-{order.Id}")).Should().BeFalse();
    }

    #endregion

    #region Return request

    [Test]
    public async Task ItQueuesAReversalWhenAReturnRequestReachesItemsRefunded()
    {
        var (order, orderItem) = await InsertPaidOrderWithOneItemAsync(quantity: 5);

        var returnRequest = new ReturnRequest
        {
            StoreId = 1,
            OrderItemId = orderItem.Id,
            CustomerId = order.CustomerId,
            ReasonForReturn = "Wrong size",
            RequestedAction = "Refund",
            Quantity = 2,
            ReturnedQuantity = 2,
            ReturnRequestStatusId = (int)ReturnRequestStatus.ItemsRefunded,
            CreatedOnUtc = DateTime.UtcNow,
            UpdatedOnUtc = DateTime.UtcNow
        };
        await _returnRequestService.InsertReturnRequestAsync(returnRequest);

        var consumer = CreateConsumer();
        await consumer.HandleEventAsync(new EntityUpdatedEvent<ReturnRequest>(returnRequest));

        var pendingPushes = await GetService<IRepository<PendingPush>>().GetAllAsync(
            query => query.Where(p => p.OrderId == order.Id), null);

        pendingPushes.Should().ContainSingle();
        pendingPushes[0].OrderItemId.Should().Be(orderItem.Id);
        pendingPushes[0].ProductId.Should().Be(orderItem.ProductId);
        pendingPushes[0].Quantity.Should().Be(2);
        pendingPushes[0].MovementType.Should().Be(PendingPushMovementType.Reversal);
        pendingPushes[0].ReversalId.Should().Be($"RETURN-{returnRequest.Id}");
    }

    [Test]
    public async Task ItQueuesNothingForAReturnRequestNotYetAtItemsRefunded()
    {
        var (order, orderItem) = await InsertPaidOrderWithOneItemAsync();

        var returnRequest = new ReturnRequest
        {
            StoreId = 1,
            OrderItemId = orderItem.Id,
            CustomerId = order.CustomerId,
            ReasonForReturn = "Wrong size",
            RequestedAction = "Refund",
            Quantity = 1,
            ReturnedQuantity = 0,
            ReturnRequestStatusId = (int)ReturnRequestStatus.Received,
            CreatedOnUtc = DateTime.UtcNow,
            UpdatedOnUtc = DateTime.UtcNow
        };
        await _returnRequestService.InsertReturnRequestAsync(returnRequest);

        var consumer = CreateConsumer();
        await consumer.HandleEventAsync(new EntityUpdatedEvent<ReturnRequest>(returnRequest));

        (await _pendingPushService.HasReversalAsync(order.Id, $"RETURN-{returnRequest.Id}")).Should().BeFalse();
    }

    [Test]
    public async Task ItDoesNotQueueAReturnReversalTwiceWhenTheRequestIsEditedAgain()
    {
        var (order, orderItem) = await InsertPaidOrderWithOneItemAsync();

        var returnRequest = new ReturnRequest
        {
            StoreId = 1,
            OrderItemId = orderItem.Id,
            CustomerId = order.CustomerId,
            ReasonForReturn = "Wrong size",
            RequestedAction = "Refund",
            Quantity = 1,
            ReturnedQuantity = 1,
            ReturnRequestStatusId = (int)ReturnRequestStatus.ItemsRefunded,
            CreatedOnUtc = DateTime.UtcNow,
            UpdatedOnUtc = DateTime.UtcNow
        };
        await _returnRequestService.InsertReturnRequestAsync(returnRequest);

        var consumer = CreateConsumer();
        await consumer.HandleEventAsync(new EntityUpdatedEvent<ReturnRequest>(returnRequest));

        //a later, unrelated edit to the same already-processed return request (e.g. a staff note) fires
        //the same generic entity-updated event again
        returnRequest.StaffNotes = "processed";
        await consumer.HandleEventAsync(new EntityUpdatedEvent<ReturnRequest>(returnRequest));

        var pendingPushes = await GetService<IRepository<PendingPush>>().GetAllAsync(
            query => query.Where(p => p.OrderId == order.Id), null);
        pendingPushes.Should().ContainSingle();
    }

    #endregion
}
