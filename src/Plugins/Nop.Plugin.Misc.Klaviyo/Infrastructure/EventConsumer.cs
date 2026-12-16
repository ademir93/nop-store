using Microsoft.AspNetCore.Http;
using Nop.Core;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Messages;
using Nop.Core.Domain.Orders;
using Nop.Core.Events;
using Nop.Core.Http;
using Nop.Plugin.Misc.Klaviyo.Services;
using Nop.Services.Customers;
using Nop.Services.Events;
using Nop.Services.Logging;
using Nop.Web.Framework.Events;

namespace Nop.Plugin.Misc.Klaviyo.Infrastructure;

/// <summary>
/// Forwards store events to Klaviyo. Every handler swallows and logs its own errors:
/// a Klaviyo problem must never stop a customer from registering or ordering.
/// </summary>
public class EventConsumer : IConsumer<CustomerRegisteredEvent>,
    IConsumer<EntityUpdatedEvent<Customer>>,
    IConsumer<EmailSubscribedEvent>,
    IConsumer<EmailUnsubscribedEvent>,
    IConsumer<EntityInsertedEvent<ShoppingCartItem>>,
    IConsumer<PageRenderingEvent>,
    IConsumer<OrderPlacedEvent>,
    IConsumer<OrderStatusChangedEvent>,
    IConsumer<OrderRefundedEvent>
{
    #region Fields

    private static readonly HashSet<string> _checkoutRoutes = new(StringComparer.InvariantCultureIgnoreCase)
    {
        NopRouteNames.Standard.CHECKOUT_ONE_PAGE,
        NopRouteNames.Standard.CHECKOUT_BILLING_ADDRESS,
        NopRouteNames.Standard.CHECKOUT_SHIPPING_ADDRESS,
        NopRouteNames.Standard.CHECKOUT_SHIPPING_METHOD,
        NopRouteNames.Standard.CHECKOUT_PAYMENT_METHOD
    };

    private readonly ICustomerService _customerService;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger _logger;
    private readonly IWorkContext _workContext;
    private readonly KlaviyoEventService _eventService;
    private readonly KlaviyoProfileService _profileService;
    private readonly KlaviyoSettings _settings;

    #endregion

    #region Ctor

    public EventConsumer(ICustomerService customerService,
        IHttpContextAccessor httpContextAccessor,
        ILogger logger,
        IWorkContext workContext,
        KlaviyoEventService eventService,
        KlaviyoProfileService profileService,
        KlaviyoSettings settings)
    {
        _customerService = customerService;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
        _workContext = workContext;
        _eventService = eventService;
        _profileService = profileService;
        _settings = settings;
    }

    #endregion

    #region Utilities

    private bool IsConfigured => !string.IsNullOrWhiteSpace(_settings.PrivateApiKey);

    private async Task SafeAsync(string action, Func<Task> handler)
    {
        if (!IsConfigured)
            return;

        try
        {
            await handler();
        }
        catch (Exception exception)
        {
            await _logger.ErrorAsync($"{KlaviyoDefaults.SystemName}: {action} failed: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// One-page checkout saves the billing address by AJAX, so no checkout page renders after a guest enters an email.
    /// Watching customer updates during checkout requests catches that moment.
    /// </summary>
    private bool IsCheckoutRequest()
    {
        var path = _httpContextAccessor.HttpContext?.Request.Path.Value;

        return path?.Contains("/checkout", StringComparison.InvariantCultureIgnoreCase) == true;
    }

    #endregion

    #region Methods

    public Task HandleEventAsync(CustomerRegisteredEvent eventMessage)
    {
        return SafeAsync("profile sync on registration", () => _profileService.SyncProfileAsync(eventMessage.Customer, force: true));
    }

    public Task HandleEventAsync(EntityUpdatedEvent<Customer> eventMessage)
    {
        return SafeAsync("customer update", async () =>
        {
            var customer = eventMessage.Entity;

            //the profile service skips the call when nothing Klaviyo cares about has changed
            await _profileService.SyncProfileAsync(customer);

            if (customer.HasShoppingCartItems && customer.BillingAddressId is > 0 && IsCheckoutRequest() && await _customerService.IsGuestAsync(customer))
                await _eventService.SendStartedCheckoutAsync(customer);
        });
    }

    public Task HandleEventAsync(EmailSubscribedEvent eventMessage)
    {
        return SafeAsync("newsletter subscribe", () => _profileService.SubscribeAsync(eventMessage.Subscription));
    }

    public Task HandleEventAsync(EmailUnsubscribedEvent eventMessage)
    {
        return SafeAsync("newsletter unsubscribe", () => _profileService.UnsubscribeAsync(eventMessage.Subscription));
    }

    public Task HandleEventAsync(EntityInsertedEvent<ShoppingCartItem> eventMessage)
    {
        return SafeAsync("Added to Cart", () => _eventService.SendAddedToCartAsync(eventMessage.Entity));
    }

    public Task HandleEventAsync(PageRenderingEvent eventMessage)
    {
        if (!_settings.SendServerEvents || !_checkoutRoutes.Contains(eventMessage.GetRouteName() ?? string.Empty))
            return Task.CompletedTask;

        return SafeAsync("Started Checkout", async () => await _eventService.SendStartedCheckoutAsync(await _workContext.GetCurrentCustomerAsync()));
    }

    public Task HandleEventAsync(OrderPlacedEvent eventMessage)
    {
        return SafeAsync("Placed Order", () => _eventService.SendPlacedOrderAsync(eventMessage.Order));
    }

    public Task HandleEventAsync(OrderStatusChangedEvent eventMessage)
    {
        return SafeAsync("order status event", () => _eventService.SendOrderStatusChangedAsync(eventMessage.Order, eventMessage.PreviousOrderStatus));
    }

    public Task HandleEventAsync(OrderRefundedEvent eventMessage)
    {
        return SafeAsync("Refunded Order", () => _eventService.SendRefundedOrderAsync(eventMessage.Order));
    }

    #endregion
}
