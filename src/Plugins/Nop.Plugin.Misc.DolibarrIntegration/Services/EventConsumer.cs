using Nop.Core.Domain.Orders;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;
using Nop.Services.Catalog;
using Nop.Services.Events;
using Nop.Services.Logging;
using Nop.Services.Orders;

namespace Nop.Plugin.Misc.DolibarrIntegration.Services;

/// <summary>
/// Represents event consumer
/// </summary>
public class EventConsumer : IConsumer<OrderPaidEvent>
{
    #region Fields

    protected readonly DolibarrIntegrationSettings _dolibarrIntegrationSettings;
    protected readonly ILogger _logger;
    protected readonly IOrderService _orderService;
    protected readonly PendingPushService _pendingPushService;
    protected readonly IProductAttributeParser _productAttributeParser;
    protected readonly IProductAttributeService _productAttributeService;

    #endregion

    #region Ctor

    public EventConsumer(DolibarrIntegrationSettings dolibarrIntegrationSettings,
        ILogger logger,
        IOrderService orderService,
        PendingPushService pendingPushService,
        IProductAttributeParser productAttributeParser,
        IProductAttributeService productAttributeService)
    {
        _dolibarrIntegrationSettings = dolibarrIntegrationSettings;
        _logger = logger;
        _orderService = orderService;
        _pendingPushService = pendingPushService;
        _productAttributeParser = productAttributeParser;
        _productAttributeService = productAttributeService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Handle the order paid event
    /// </summary>
    /// <param name="eventMessage">The event message.</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task HandleEventAsync(OrderPaidEvent eventMessage)
    {
        var orderId = eventMessage.Order.Id;

        if (!DolibarrHttpClient.IsConfigured(_dolibarrIntegrationSettings))
        {
            await _logger.InformationAsync(
                $"Dolibarr order paid: order {orderId} not queued, integration is not configured (enabled={_dolibarrIntegrationSettings.Enabled})");

            return;
        }

        try
        {
            var orderItems = await _orderService.GetOrderItemsAsync(orderId);

            await _logger.InformationAsync($"Dolibarr order paid: order {orderId} received, {orderItems.Count} order item(s)");

            var pendingPushes = new List<PendingPush>();
            foreach (var orderItem in orderItems)
                pendingPushes.Add(await MapOrderItemAsync(orderItem));

            //an order with nothing sellable queues nothing
            if (pendingPushes.Count == 0)
            {
                await _logger.InformationAsync($"Dolibarr order paid: order {orderId} has nothing to queue");

                return;
            }

            //queue the sale and return - delivery to Dolibarr is the drain task's job, not this consumer's;
            //no outbound call is made here, so an ERP outage or a slow response can never affect checkout
            await _pendingPushService.InsertPendingPushesAsync(pendingPushes);
        }
        catch (Exception exception)
        {
            //the event publisher logs a consumer's exception without the order it was handling
            await _logger.ErrorAsync($"Dolibarr order paid: order {orderId} could not be queued", exception);

            throw;
        }
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Map an order item to a pending push row
    /// </summary>
    /// <param name="orderItem">Order item</param>
    /// <returns>The asynchronous task whose result contains the mapped row</returns>
    /// <exception cref="InvalidOperationException">
    /// The order item carries attributes but none is the configured size attribute, or the configured
    /// size attribute matched but its selected value could not be resolved
    /// </exception>
    protected async Task<PendingPush> MapOrderItemAsync(OrderItem orderItem)
    {
        string attribute = null;
        string attributeValue = null;

        var mappings = await _productAttributeParser.ParseProductAttributeMappingsAsync(orderItem.AttributesXml);
        foreach (var mapping in mappings)
        {
            var productAttribute = await _productAttributeService.GetProductAttributeByIdAsync(mapping.ProductAttributeId);
            if (productAttribute is null ||
                !string.Equals(productAttribute.Name, _dolibarrIntegrationSettings.SizeAttributeName, StringComparison.OrdinalIgnoreCase))
                continue;

            attribute = productAttribute.Name;
            attributeValue = (await _productAttributeParser
                .ParseProductAttributeValuesAsync(orderItem.AttributesXml, mapping.Id)).FirstOrDefault()?.Name;
            break;
        }

        //a line carrying attributes must resolve a complete pair or fail loudly - silently sending no
        //pair (when one was expected) or an attribute without its value risks the wrong variant match
        if (mappings.Count > 0 && attribute is null)
            throw new InvalidOperationException(
                $"Order item {orderItem.Id} has attributes but none is the configured size attribute '{_dolibarrIntegrationSettings.SizeAttributeName}'");

        if (attribute is not null && string.IsNullOrWhiteSpace(attributeValue))
            throw new InvalidOperationException(
                $"Order item {orderItem.Id} matched the configured size attribute '{_dolibarrIntegrationSettings.SizeAttributeName}' but its selected value could not be resolved");

        return new PendingPush
        {
            OrderItemId = orderItem.Id,
            OrderId = orderItem.OrderId,
            MovementType = PendingPushMovementType.Sale,
            Quantity = orderItem.Quantity,
            ProductId = orderItem.ProductId,
            Attribute = attribute,
            AttributeValue = attributeValue,
            State = PendingPushState.Pending,
            CreatedOnUtc = DateTime.UtcNow
        };
    }

    #endregion
}
