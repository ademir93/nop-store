using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Events;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;
using Nop.Services.Events;
using Nop.Services.Logging;
using Nop.Services.Orders;

namespace Nop.Plugin.Misc.DolibarrIntegration.Services;

/// <summary>
/// Represents the event consumer that queues compensating movements - reversing a previously completed
/// order, in whole or in part - for a cancellation, a full refund, or an accepted return. Each trigger
/// queues rows through the same durable, retried queue a sale uses; delivery is the drain task's job,
/// not this consumer's, matching <see cref="EventConsumer"/>
/// </summary>
/// <remarks>
/// A partial refund is deliberately not handled here: nopCommerce's own refund is amount-only
/// (<see cref="Order.RefundedAmount"/>), with no per-order-item quantity anywhere in core to say which
/// lines a partial amount corresponds to, and this integration does not change core to invent one. Only
/// a refund that clears the order in full is treated as a reversal, the same as a cancellation. Per-line
/// compensation for a real partial return is what <see cref="ReturnRequest"/> completion covers instead,
/// since a return request already carries the specific order item and quantity
/// </remarks>
public class ReversalEventConsumer :
    IConsumer<OrderStatusChangedEvent>,
    IConsumer<OrderRefundedEvent>,
    IConsumer<EntityUpdatedEvent<ReturnRequest>>
{
    #region Fields

    protected readonly DolibarrIntegrationSettings _dolibarrIntegrationSettings;
    protected readonly ILogger _logger;
    protected readonly IOrderService _orderService;
    protected readonly PendingPushService _pendingPushService;

    #endregion

    #region Ctor

    public ReversalEventConsumer(DolibarrIntegrationSettings dolibarrIntegrationSettings,
        ILogger logger,
        IOrderService orderService,
        PendingPushService pendingPushService)
    {
        _dolibarrIntegrationSettings = dolibarrIntegrationSettings;
        _logger = logger;
        _orderService = orderService;
        _pendingPushService = pendingPushService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Log that an event was not handled because the integration is disabled or has no usable URL
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected async Task LogNotConfiguredAsync()
    {
        await _logger.InformationAsync(
            $"Dolibarr reversal: event ignored, integration is not configured (enabled={_dolibarrIntegrationSettings.Enabled})");
    }

    /// <summary>
    /// Queue a reversal for every line of an order, unless one is already queued under the same
    /// reversal id
    /// </summary>
    /// <param name="order">The order to reverse in full</param>
    /// <param name="reversalId">The reversal id to queue the order's lines under</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected async Task QueueWholeOrderReversalAsync(Order order, string reversalId)
    {
        if (await _pendingPushService.HasReversalAsync(order.Id, reversalId))
        {
            await _logger.InformationAsync($"Dolibarr reversal: order {order.Id} already has reversal {reversalId} queued, nothing to do");

            return;
        }

        var orderItems = await _orderService.GetOrderItemsAsync(order.Id);
        if (orderItems.Count == 0)
        {
            await _logger.InformationAsync($"Dolibarr reversal: order {order.Id} has no order items, reversal {reversalId} not queued");

            return;
        }

        var pendingPushes = new List<PendingPush>();
        foreach (var orderItem in orderItems)
        {
            //a narrower reversal (an accepted return of part of this line) may already have claimed some
            //of its quantity; claiming the full original quantity again would make Dolibarr refuse the
            //whole call as over-reversing that line, since it enforces this per line, not per call
            var claimed = await _pendingPushService.GetClaimedReversalQuantityAsync(orderItem.Id);
            var outstanding = orderItem.Quantity - claimed;
            if (outstanding <= 0)
            {
                await _logger.InformationAsync(
                    $"Dolibarr reversal {reversalId}: order item {orderItem.Id} of order {order.Id} is fully claimed by earlier reversals " +
                    $"(qty={orderItem.Quantity}, claimed={claimed}), skipped");

                continue;
            }

            if (claimed > 0)
            {
                await _logger.InformationAsync(
                    $"Dolibarr reversal {reversalId}: order item {orderItem.Id} of order {order.Id} is partly claimed by earlier reversals " +
                    $"(qty={orderItem.Quantity}, claimed={claimed}), queuing the outstanding {outstanding}");
            }

            pendingPushes.Add(new PendingPush
            {
                OrderItemId = orderItem.Id,
                OrderId = orderItem.OrderId,
                MovementType = PendingPushMovementType.Reversal,
                ReversalId = reversalId,
                Quantity = outstanding,
                ProductId = orderItem.ProductId,
                State = PendingPushState.Pending,
                CreatedOnUtc = DateTime.UtcNow
            });
        }

        if (pendingPushes.Count == 0)
        {
            await _logger.InformationAsync($"Dolibarr reversal {reversalId}: every line of order {order.Id} is already reversed, nothing queued");

            return;
        }

        await _logger.InformationAsync($"Dolibarr reversal {reversalId}: queuing {pendingPushes.Count} line(s) of order {order.Id}");

        await _pendingPushService.InsertPendingPushesAsync(pendingPushes);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Handle the order status changed event: a paid order moving to <see cref="OrderStatus.Cancelled"/>
    /// queues a compensating movement for its lines. Any other transition, or a cancelled order that was
    /// never paid (so was never reported to Dolibarr in the first place), queues nothing
    /// </summary>
    /// <param name="eventMessage">The event message</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task HandleEventAsync(OrderStatusChangedEvent eventMessage)
    {
        if (!DolibarrHttpClient.IsConfigured(_dolibarrIntegrationSettings))
        {
            await LogNotConfiguredAsync();

            return;
        }

        var order = eventMessage.Order;
        if (order.OrderStatus != OrderStatus.Cancelled || order.PaymentStatus != PaymentStatus.Paid)
        {
            await _logger.InformationAsync(
                $"Dolibarr reversal: order {order.Id} status change ignored (orderStatus={order.OrderStatus}, paymentStatus={order.PaymentStatus}), " +
                "only a paid order that is cancelled is reversed");

            return;
        }

        await _logger.InformationAsync($"Dolibarr reversal: order {order.Id} was cancelled after payment");

        await QueueWholeOrderReversalAsync(order, $"CANCEL-{order.Id}");
    }

    /// <summary>
    /// Handle the order refunded event. Only a refund that clears the order in full (nothing left
    /// outstanding after this call) queues a compensating movement, for every line, the same as a
    /// cancellation - see the type-level remarks for why a partial refund is not handled here
    /// </summary>
    /// <param name="eventMessage">The event message</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task HandleEventAsync(OrderRefundedEvent eventMessage)
    {
        if (!DolibarrHttpClient.IsConfigured(_dolibarrIntegrationSettings))
        {
            await LogNotConfiguredAsync();

            return;
        }

        var order = eventMessage.Order;
        if (order.RefundedAmount < order.OrderTotal)
        {
            await _logger.InformationAsync(
                $"Dolibarr reversal: order {order.Id} partial refund ignored (refunded={order.RefundedAmount}, total={order.OrderTotal}), " +
                "only a refund that clears the order in full is reversed");

            return;
        }

        await _logger.InformationAsync($"Dolibarr reversal: order {order.Id} was refunded in full (refunded={order.RefundedAmount}, total={order.OrderTotal})");

        await QueueWholeOrderReversalAsync(order, $"REFUND-{order.Id}");
    }

    /// <summary>
    /// Handle a return request update. Queues a compensating movement for the returned variant and
    /// quantity once the request reaches <see cref="ReturnRequestStatus.ItemsRefunded"/> - the outcome
    /// that keeps the goods at the store and puts them back on sale, as opposed to
    /// <see cref="ReturnRequestStatus.ItemsRepaired"/>, which sends them back to the customer. This
    /// event fires on every edit of a return request, not only the transition into that status, so the
    /// reversal id (keyed on the return request's own id) is what keeps a repeat edit a no-op
    /// </summary>
    /// <param name="eventMessage">The event message</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task HandleEventAsync(EntityUpdatedEvent<ReturnRequest> eventMessage)
    {
        if (!DolibarrHttpClient.IsConfigured(_dolibarrIntegrationSettings))
        {
            await LogNotConfiguredAsync();

            return;
        }

        var returnRequest = eventMessage.Entity;
        if (returnRequest.ReturnRequestStatus != ReturnRequestStatus.ItemsRefunded || returnRequest.ReturnedQuantity <= 0)
        {
            await _logger.InformationAsync(
                $"Dolibarr reversal: return request {returnRequest.Id} update ignored (status={returnRequest.ReturnRequestStatus}, " +
                $"returnedQuantity={returnRequest.ReturnedQuantity}), only items refunded with a returned quantity is reversed");

            return;
        }

        var orderItem = await _orderService.GetOrderItemByIdAsync(returnRequest.OrderItemId);
        if (orderItem is null)
        {
            await _logger.WarningAsync(
                $"Dolibarr reversal: return request {returnRequest.Id} not reversed, its order item {returnRequest.OrderItemId} was not found");

            return;
        }

        var reversalId = $"RETURN-{returnRequest.Id}";
        if (await _pendingPushService.HasReversalAsync(orderItem.OrderId, reversalId))
        {
            await _logger.InformationAsync($"Dolibarr reversal: order {orderItem.OrderId} already has reversal {reversalId} queued, nothing to do");

            return;
        }

        await _logger.InformationAsync(
            $"Dolibarr reversal {reversalId}: queuing order item {orderItem.Id} of order {orderItem.OrderId}, qty={returnRequest.ReturnedQuantity}");

        await _pendingPushService.InsertPendingPushesAsync([new PendingPush
        {
            OrderItemId = orderItem.Id,
            OrderId = orderItem.OrderId,
            MovementType = PendingPushMovementType.Reversal,
            ReversalId = reversalId,
            Quantity = returnRequest.ReturnedQuantity,
            ProductId = orderItem.ProductId,
            State = PendingPushState.Pending,
            CreatedOnUtc = DateTime.UtcNow
        }]);
    }

    #endregion
}
