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

        var lines = new List<OrderProductLine>();
        foreach (var orderItem in orderItems)
            lines.Add(await MapOrderItemAsync(orderItem));

        await _dolibarrHttpClient.NotifyOrderCompletedAsync(lines);
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Map an order item to a Dolibarr order product line
    /// </summary>
    /// <param name="orderItem">Order item</param>
    /// <returns>The asynchronous task whose result contains the mapped line</returns>
    protected async Task<OrderProductLine> MapOrderItemAsync(OrderItem orderItem)
    {
        var attribute = string.Empty;
        var attributeValue = string.Empty;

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

        return new OrderProductLine
        {
            OrderId = orderItem.OrderId,
            ProductId = orderItem.ProductId,
            Attribute = attribute,
            AttributeValue = attributeValue,
            Quantity = orderItem.Quantity
        };
    }

    #endregion
}
