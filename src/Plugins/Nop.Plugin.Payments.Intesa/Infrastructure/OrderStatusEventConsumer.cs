using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.Intesa.Services;
using Nop.Services.Events;
using Nop.Services.Logging;
using Nop.Services.Orders;

namespace Nop.Plugin.Payments.Intesa.Infrastructure;

/// <summary>
/// Reverts the automatic Pending -> Processing order status change that the core applies when an
/// Intesa order is marked as paid (the merchant wants the payment to change PaymentStatus only,
/// never OrderStatus).
/// <para>
/// Why reverting here works: <c>OrderProcessingService.SetOrderStatusAsync</c>
/// (src/Libraries/Nop.Services/Orders/OrderProcessingService.cs) sets and saves the new status
/// (lines 1006-1007), then publishes <c>OrderStatusChangedEvent</c> and — per the core comment
/// "notify and allow event handlers to change status" — checks at lines 1011-1012 whether the
/// status still differs from the previous one: <c>if (prevOrderStatus == order.OrderStatus) return;</c>.
/// By setting the status back to its previous value inside this consumer, that early return fires,
/// which also suppresses the "Order status has been changed to..." order note (line 1015) and the
/// "Order processing" customer email (lines 1017-1031). Every other side effect of marking the
/// order as paid (PaymentStatus = Paid, paid date, order notes, "order paid" notifications) has
/// already run or runs independently of the order status.
/// </para>
/// <para>
/// Consumers implementing <c>IConsumer&lt;T&gt;</c> are discovered and registered automatically by
/// nopCommerce's type finder (see NopStartup), so no manual DI registration is needed.
/// </para>
/// </summary>
public class OrderStatusEventConsumer : IConsumer<OrderStatusChangedEvent>
{
    #region Fields

    protected readonly ILogger _logger;
    protected readonly IOrderService _orderService;

    #endregion

    #region Ctor

    public OrderStatusEventConsumer(ILogger logger,
        IOrderService orderService)
    {
        _logger = logger;
        _orderService = orderService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Handle the order status changed event
    /// </summary>
    /// <param name="eventMessage">Event message</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task HandleEventAsync(OrderStatusChangedEvent eventMessage)
    {
        //the critical filter: IntesaOrderStatusScope is only active inside our own payment callback
        //flow (IntesaService sets it around MarkOrderAsPaidAsync). This guarantees we never touch
        //status changes made by an admin by hand or by any other code path.
        if (!IntesaOrderStatusScope.IsSuppressed)
            return;

        //only orders paid through this plugin
        var order = eventMessage.Order;
        if (order is null || order.PaymentMethodSystemName != IntesaDefaults.SystemName)
            return;

        //only the specific automatic transition triggered by MarkOrderAsPaidAsync ->
        //CheckOrderStatusAsync -> SetOrderStatusAsync (Pending -> Processing)
        if (eventMessage.PreviousOrderStatus != OrderStatus.Pending || order.OrderStatus != OrderStatus.Processing)
            return;

        //revert to the previous status; SetOrderStatusAsync then sees prevOrderStatus == order.OrderStatus
        //and returns early, skipping the status-change order note and the customer notification email
        order.OrderStatusId = (int)eventMessage.PreviousOrderStatus;
        await _orderService.UpdateOrderAsync(order);

        await _logger.InformationAsync($"Intesa payment: order {order.CustomOrderNumber} was paid; the automatic order status change to Processing was suppressed and the status was left as Pending");
    }

    #endregion
}
