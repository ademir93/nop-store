using Nop.Core.Domain.Orders;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;
using Nop.Services.Catalog;
using Nop.Services.Events;
using Nop.Services.Orders;

namespace Nop.Plugin.Misc.DolibarrIntegration.Services;

/// <summary>
/// Represents event consumer
/// </summary>
public class EventConsumer : IConsumer<OrderPaidEvent>
{
    #region Fields

    protected readonly DolibarrHttpClient _dolibarrHttpClient;
    protected readonly DolibarrIntegrationSettings _dolibarrIntegrationSettings;
    protected readonly IOrderService _orderService;
    protected readonly IProductAttributeParser _productAttributeParser;
    protected readonly IProductAttributeService _productAttributeService;

    #endregion

    #region Ctor

    public EventConsumer(DolibarrHttpClient dolibarrHttpClient,
        DolibarrIntegrationSettings dolibarrIntegrationSettings,
        IOrderService orderService,
        IProductAttributeParser productAttributeParser,
        IProductAttributeService productAttributeService)
    {
        _dolibarrHttpClient = dolibarrHttpClient;
        _dolibarrIntegrationSettings = dolibarrIntegrationSettings;
        _orderService = orderService;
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
        if (!DolibarrHttpClient.IsConfigured(_dolibarrIntegrationSettings))
            return;

        var orderItems = await _orderService.GetOrderItemsAsync(eventMessage.Order.Id);

        var items = new List<OrderCompletedRequestItem>();
        foreach (var orderItem in orderItems)
            items.Add(await MapOrderItemAsync(orderItem));

        //the module rejects an empty items array outright; an order with nothing sellable sends nothing
        if (items.Count == 0)
            return;

        //the response (already_completed, per-item stock) is read by the client and available here;
        //nothing consumes it yet - wiring it into retry/observability is out of scope for this change
        await _dolibarrHttpClient.NotifyOrderCompletedAsync(new OrderCompletedRequest
        {
            OrderId = eventMessage.Order.Id,
            Items = items
        });
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Map an order item to a Dolibarr order completed request item
    /// </summary>
    /// <param name="orderItem">Order item</param>
    /// <returns>The asynchronous task whose result contains the mapped item</returns>
    /// <exception cref="InvalidOperationException">
    /// The order item carries attributes but none is the configured size attribute, or the configured
    /// size attribute matched but its selected value could not be resolved
    /// </exception>
    protected async Task<OrderCompletedRequestItem> MapOrderItemAsync(OrderItem orderItem)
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

        if (attribute is not null && string.IsNullOrEmpty(attributeValue))
            throw new InvalidOperationException(
                $"Order item {orderItem.Id} matched the configured size attribute '{_dolibarrIntegrationSettings.SizeAttributeName}' but its selected value could not be resolved");

        return new OrderCompletedRequestItem
        {
            ProductId = orderItem.ProductId,
            Attribute = attribute,
            AttributeValue = attributeValue,
            Quantity = orderItem.Quantity
        };
    }

    #endregion
}
