using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Http;
using Nop.Plugin.Payments.Intesa.Models;
using Nop.Plugin.Payments.Intesa.Services;
using Nop.Services.Logging;
using Nop.Services.Orders;

namespace Nop.Plugin.Payments.Intesa.Controllers;

/// <summary>
/// Represents the public gateway controller: redirect to the bank-hosted page, the okUrl/failUrl
/// callbacks and the post-payment landing page.
/// Deliberately derives from plain <see cref="Controller"/> (not BasePublicController): the bank callbacks
/// are unauthenticated cross-site POSTs, and the public-store filter stack (guest account creation,
/// language SEO code, etc.) must not run for them. Antiforgery validation is opt-in per controller in
/// this codebase; [IgnoreAntiforgeryToken] is applied on the callbacks as an explicit belt-and-braces.
/// </summary>
public class IntesaGatewayController : Controller
{
    #region Fields

    protected readonly IIntesaService _intesaService;
    protected readonly ILogger _logger;
    protected readonly IOrderService _orderService;
    protected readonly IStoreContext _storeContext;
    protected readonly IWebHelper _webHelper;
    protected readonly IWorkContext _workContext;
    protected readonly PaymentSettings _paymentSettings;

    /// <summary>
    /// How long after order placement the redirect is considered part of the initial checkout flow
    /// (mirrors core's window in CheckoutController.OpcCompleteRedirectionPayment)
    /// </summary>
    protected static readonly TimeSpan InitialPaymentWindow = TimeSpan.FromMinutes(3);

    #endregion

    #region Ctor

    public IntesaGatewayController(IIntesaService intesaService,
        ILogger logger,
        IOrderService orderService,
        IStoreContext storeContext,
        IWebHelper webHelper,
        IWorkContext workContext,
        PaymentSettings paymentSettings)
    {
        _intesaService = intesaService;
        _logger = logger;
        _orderService = orderService;
        _storeContext = storeContext;
        _webHelper = webHelper;
        _workContext = workContext;
        _paymentSettings = paymentSettings;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Renders the auto-submitting form towards the bank-hosted payment page.
    /// Keyed by order GUID only: amount, currency and oid are derived server-side from the order,
    /// so the customer cannot tamper with any gateway parameter through the querystring.
    /// </summary>
    /// <param name="orderGuid">The order GUID</param>
    public async Task<IActionResult> Redirect(Guid orderGuid)
    {
        var order = await _orderService.GetOrderByGuidAsync(orderGuid);
        if (order == null || order.Deleted)
            return RedirectToRoute(NopRouteNames.General.HOMEPAGE);

        //the order must belong to the customer initiating the redirect
        var customer = await _workContext.GetCurrentCustomerAsync();
        if (order.CustomerId != customer.Id)
        {
            await _logger.WarningAsync($"Intesa payment: customer {customer.Id} attempted to start a payment redirect for order {order.Id} belonging to customer {order.CustomerId}");
            return RedirectToRoute(NopRouteNames.General.HOMEPAGE);
        }

        //only orders placed with this plugin can be paid here
        if (!string.Equals(order.PaymentMethodSystemName, IntesaDefaults.SystemName, StringComparison.OrdinalIgnoreCase))
            return RedirectToRoute(NopRouteNames.General.HOMEPAGE);

        //the order must belong to the store this request arrived at (mirrors the callback's check):
        //the request is signed with the ORDER's store key while okUrl/failUrl point at the CURRENT
        //store, so a cross-store redirect would produce a form whose callback can never validate
        var currentStore = await _storeContext.GetCurrentStoreAsync();
        if (order.StoreId != currentStore.Id)
        {
            await _logger.WarningAsync($"Intesa payment: redirect for order {order.Id} of store {order.StoreId} was requested on store {currentStore.Id}; rejecting");
            return RedirectToRoute(NopRouteNames.General.HOMEPAGE);
        }

        //mirror core's re-posting rules (PaymentService.CanRePostProcessPaymentAsync): a paid or
        //cancelled order must never produce a fresh gateway form - replaying this URL from browser
        //history would otherwise trigger a second real charge
        if (order.OrderStatus == OrderStatus.Cancelled || order.PaymentStatus != PaymentStatus.Pending)
            return RedirectToRoute(NopRouteNames.Standard.ORDER_DETAILS, new { orderId = order.Id });

        //within the initial window this is the checkout redirect itself; after that it is a re-post
        //and the store-level AllowRePostingPayments switch governs it
        if (DateTime.UtcNow - order.CreatedOnUtc > InitialPaymentWindow && !_paymentSettings.AllowRePostingPayments)
            return RedirectToRoute(NopRouteNames.Standard.ORDER_DETAILS, new { orderId = order.Id });

        var (gatewayUrl, parameters) = await _intesaService.CreateRedirectParametersAsync(order);
        if (gatewayUrl == null || parameters == null)
            return RedirectToRoute(NopRouteNames.Standard.ORDER_DETAILS, new { orderId = order.Id });

        //the gateway URL travels only as the form action (never as a hidden input), and the store key never leaves the server
        ViewData["GatewayUrl"] = gatewayUrl;

        return View("~/Plugins/Payments.Intesa/Views/Redirect.cshtml", parameters);
    }

    /// <summary>
    /// okUrl callback: the bank POSTs the transaction result through the customer's browser
    /// </summary>
    [HttpPost]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Success()
    {
        return await HandleCallbackAsync();
    }

    /// <summary>
    /// failUrl callback: the bank POSTs the decline/error result through the customer's browser
    /// </summary>
    [HttpPost]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Fail()
    {
        return await HandleCallbackAsync();
    }

    /// <summary>
    /// Session-independent post-payment landing page. The callback redirect chain originates from
    /// the bank's cross-site POST, on which browsers do not reliably send the customer cookie, so a
    /// server-side redirect straight to checkout/completed would land an apparently-anonymous
    /// visitor there and bounce them to the homepage. This interstitial renders without needing the
    /// session (keyed by the unguessable order GUID) and navigates CLIENT-side (JS, with a noscript
    /// link) - that navigation is same-site, so the cookie is sent and the customer reaches the page.
    /// It always forwards to the receipt page, which shows the bank's transaction result.
    /// </summary>
    /// <param name="orderGuid">The order GUID</param>
    public async Task<IActionResult> Landing(Guid orderGuid)
    {
        var order = await _orderService.GetOrderByGuidAsync(orderGuid);
        if (order == null || order.Deleted)
            return RedirectToRoute(NopRouteNames.General.HOMEPAGE);

        //the receipt page renders the bank's result for both successful and failed payments
        var targetUrl = Url.RouteUrl(IntesaDefaults.ReceiptRouteName, new { orderGuid = order.OrderGuid });

        //Url.RouteUrl returns null on generation failure; an empty target would make the view's
        //location.replace('') reload this page in a tight loop - fall back to the store homepage
        if (string.IsNullOrEmpty(targetUrl))
            targetUrl = _webHelper.GetStoreLocation();

        return View("~/Plugins/Payments.Intesa/Views/Landing.cshtml", targetUrl);
    }

    /// <summary>
    /// Post-payment receipt page: renders the bank's transaction result (order ID, AuthCode,
    /// Response, ProcReturnCode, transaction date, mdStatus). Like <see cref="Landing"/> it is
    /// keyed by the unguessable order GUID because the customer session may not be established
    /// yet at this point in the callback chain (the bank's cross-site POST does not reliably
    /// carry the customer cookie).
    /// </summary>
    /// <param name="orderGuid">The order GUID</param>
    public async Task<IActionResult> Receipt(Guid orderGuid)
    {
        var order = await _orderService.GetOrderByGuidAsync(orderGuid);
        if (order == null || order.Deleted)
            return RedirectToRoute(NopRouteNames.General.HOMEPAGE);

        //only orders placed with this plugin have a bank transaction to display
        if (!string.Equals(order.PaymentMethodSystemName, IntesaDefaults.SystemName, StringComparison.OrdinalIgnoreCase))
            return RedirectToRoute(NopRouteNames.General.HOMEPAGE);

        var transaction = await _intesaService.GetLatestTransactionAsync(order.Id);

        var model = new IntesaReceiptModel
        {
            OrderId = transaction?.Oid ?? order.CustomOrderNumber,
            AuthCode = transaction?.AuthCode,
            Response = transaction?.Response,
            ProcReturnCode = transaction?.ProcReturnCode,
            TrxDate = transaction?.TrxDate,
            MdStatus = transaction?.MdStatus,
            ErrorMessage = !string.IsNullOrEmpty(transaction?.ErrMsg) ? transaction.ErrMsg : transaction?.MdErrorMsg,
            Paid = order.PaymentStatus == PaymentStatus.Paid,
            OrderDetailsId = order.Id
        };

        return View("~/Plugins/Payments.Intesa/Views/Receipt.cshtml", model);
    }

    #endregion

    #region Utilities

    /// <summary>
    /// The single shared handler for both callbacks: the outcome is decided solely by the validated
    /// response fields, never by which of the two URLs the browser happened to hit.
    /// Requests that fail authentication (invalid hash, unknown order, sanity-check failure) are sent
    /// to the homepage: revealing an order-details URL would leak the oid-to-internal-id mapping to
    /// unauthenticated callers.
    /// </summary>
    protected virtual async Task<IActionResult> HandleCallbackAsync()
    {
        try
        {
            var result = await _intesaService.ProcessCallbackAsync(Request.Form);

            if (result.Order == null)
                return RedirectToRoute(NopRouteNames.General.HOMEPAGE);

            //authenticated callback: hand the browser to the session-independent landing page,
            //which forwards client-side to checkout/completed or order details (see Landing)
            return RedirectToRoute(IntesaDefaults.LandingRouteName, new { orderGuid = result.Order.OrderGuid });
        }
        catch (Exception exception)
        {
            //never let an exception escape an anonymous bank-facing endpoint
            await _logger.ErrorAsync("Intesa payment: unhandled error while processing the bank callback", exception);
            return RedirectToRoute(NopRouteNames.General.HOMEPAGE);
        }
    }

    #endregion
}
