using Microsoft.AspNetCore.Http;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Shipping;
using Nop.Core.Events;
using Nop.Plugin.Shipping.Dexpress.Domain;
using Nop.Plugin.Shipping.Dexpress.Services;
using Nop.Services.Catalog;
using Nop.Services.Common;
using Nop.Services.Events;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.Orders;
using Nop.Services.Shipping;

namespace Nop.Plugin.Shipping.Dexpress;

public class EventConsumer : IConsumer<OrderStatusChangedEvent>,
    IConsumer<EntityInsertedEvent<Address>>,
    IConsumer<EntityUpdatedEvent<Address>>
{
    /// <summary>
    /// HttpContext.Items key that other plugins set to suppress automatic shipment creation for the
    /// current request. Mirrors IntesaDefaults.SuppressAutoShipmentCreationKey in
    /// Nop.Plugin.Payments.Intesa - the literal is duplicated on purpose because there is no project
    /// reference between the plugins (a cross-plugin ProjectReference would duplicate the assembly
    /// across plugin folders); the two literals must stay in sync.
    /// </summary>
    private const string SuppressAutoShipmentCreationKey = "Nop.SuppressAutoShipmentCreation";

    private readonly IOrderService _orderService;
    private readonly IProductService _productService;
    private readonly IShipmentService _shipmentService;
    private readonly IEventPublisher _eventPublisher;
    private readonly INotificationService _notificationService;
    private readonly ILocalizationService _localizationService;
    private readonly IDexpressService _dexpressService;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public EventConsumer(
        IOrderService orderService,
        IProductService productService,
        IShipmentService shipmentService,
        IEventPublisher eventPublisher,
        INotificationService notificationService,
        ILocalizationService localizationService,
        IDexpressService dexpressService,
        IHttpContextAccessor httpContextAccessor
    )
    {
        _orderService = orderService;
        _productService = productService;
        _shipmentService = shipmentService;
        _eventPublisher = eventPublisher;
        _notificationService = notificationService;
        _localizationService = localizationService;
        _dexpressService = dexpressService;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task HandleEventAsync(OrderStatusChangedEvent eventMessage)
    {
        var order = eventMessage.Order;
        if (order == null)
            return;

        //only the real Pending -> Processing transition may create a shipment
        if (eventMessage.PreviousOrderStatus != OrderStatus.Pending)
            return;

        if (order.OrderStatus != OrderStatus.Processing)
            return;

        //a payment plugin flagged this request as a transient status change - do not auto-create a shipment
        var items = _httpContextAccessor.HttpContext?.Items;
        if (items != null && items.TryGetValue(SuppressAutoShipmentCreationKey, out var suppress) && suppress is true)
            return;

        var checkOrderDexpress = await _dexpressService.GetDexpressOrderAsync(order.Id);

        if (checkOrderDexpress?.Id > 0)
            return; // Already processed by Dexpress

        var orderItems = await _orderService.GetOrderItemsAsync(order.Id, isShipEnabled: true);
        if (orderItems == null || !orderItems.Any())
            return;
        
        var productIds = orderItems.Select(oi => oi.ProductId).Distinct().ToList();
        var productTasks = productIds.ToDictionary(id => id, id => _productService.GetProductByIdAsync(id));
        await Task.WhenAll(productTasks.Values);
        var products = productTasks.ToDictionary(kv => kv.Key, kv => kv.Value.Result);
        
        var productsByWarehouse = products.Values
            .Where(p => p != null)
            .GroupBy(p => p.WarehouseId > 0 ? p.WarehouseId : 0)
            .ToDictionary(g => g.Key, g => g.ToList());
        
        
        foreach (var shippments in productsByWarehouse)
        {
            var shipment = await _dexpressService.CreateDexpressShipmentAsync(
                order,
                shippments.Key,
                orderItems.Where(oi => shippments.Value.Any(p => p.Id == oi.ProductId)).ToList(),
                shippments.Value
            );
            await _eventPublisher.PublishAsync(new ShipmentCreatedEvent(shipment));
        }
        
        await _orderService.InsertOrderNoteAsync(new OrderNote
        {
            OrderId = order.Id,
            Note = "A shipment has been added",
            DisplayToCustomer = false,
            CreatedOnUtc = DateTime.Now
        });

        var orderDexpress = await _dexpressService.PostDexpressOrderAsync(new DexpressOrder
        {
            OrderId = order.Id, OrderDate = order.CreatedOnUtc
        });
        
        var message = await _localizationService.GetResourceAsync("Admin.Orders.Shipments.Added");
        _notificationService.SuccessNotification(message);
    }

    /// <summary>
    /// Persists the Dexpress municipality/town/street posted with a public address form whenever
    /// an Address is inserted or updated (My Account add/edit and checkout's NEW-address path).
    /// Checkout's address-REUSE path fires no entity event at all - that path is covered by
    /// <see cref="Infrastructure.DexpressAddressFilter"/>; the shared service routine is
    /// idempotent per request, so overlap between the two is harmless.
    /// </summary>
    public async Task HandleEventAsync(EntityInsertedEvent<Address> eventMessage)
    {
        await _dexpressService.PersistDexpressLocationFromFormAsync(eventMessage.Entity);
    }

    public async Task HandleEventAsync(EntityUpdatedEvent<Address> eventMessage)
    {
        await _dexpressService.PersistDexpressLocationFromFormAsync(eventMessage.Entity);
    }
}