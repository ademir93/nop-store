using Microsoft.AspNetCore.Http;
using Nop.Core;
using Nop.Core.Domain.Cms;
using Nop.Core.Domain.Messages;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.Intesa.Components;
using Nop.Services.Cms;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.Orders;
using Nop.Services.Payments;
using Nop.Services.Plugins;
using Nop.Web.Framework.Infrastructure;

namespace Nop.Plugin.Payments.Intesa;

/// <summary>
/// Banca Intesa (NestPay 3D Pay Hosting) payment processor
/// </summary>
public class IntesaPaymentProcessor : BasePlugin, IPaymentMethod, IWidgetPlugin
{
    #region Fields

    //%Order.OrderNumber% resolves to the order's CustomOrderNumber - the number the customer sees
    protected static readonly string DefaultTemplateSubject = "%Store.Name%. Payment update for order #%Order.OrderNumber%";

    //default body of the customer notification. Deliberately mirrors the core "OrderPlaced.CustomerNotification"
    //template (Nop.Services.Installation.InstallRequiredData) line-for-line - header, order number/details
    //link/date, billing address, conditional shipping address, %Order.Product(s)% - so the payment email reads
    //like the store's other order emails. Additions: payment status in the intro sentence, "Payment Method"
    //line, a "Payment Information" section rendering the %Intesa.TransactionTable% token, and the seller's
    //fiscal identification (%Store.FiscalInfo%) as a footer
    protected static readonly string DefaultTemplateBody =
        $"<p>{Environment.NewLine}<a href=\"%Store.URL%\">%Store.Name%</a>{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Hello %Order.CustomerFullName%,{Environment.NewLine}<br />{Environment.NewLine}Thanks for buying from <a href=\"%Store.URL%\">%Store.Name%</a>. The status of your payment is: <strong>%Intesa.StatusName%</strong>. Below is the summary of the order.{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Order Number: %Order.OrderNumber%{Environment.NewLine}<br />{Environment.NewLine}Order Details: <a target=\"_blank\" href=\"%Order.OrderURLForCustomer%\">%Order.OrderURLForCustomer%</a>{Environment.NewLine}<br />{Environment.NewLine}Date Ordered: %Order.CreatedOn%{Environment.NewLine}<br />{Environment.NewLine}Payment Method: %Order.PaymentMethod%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Payment Information{Environment.NewLine}<br />{Environment.NewLine}%Intesa.TransactionTable%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Billing Address{Environment.NewLine}<br />{Environment.NewLine}%Order.BillingFirstName% %Order.BillingLastName%{Environment.NewLine}<br />{Environment.NewLine}%Order.BillingAddress1%{Environment.NewLine}<br />{Environment.NewLine}%Order.BillingAddress2%{Environment.NewLine}<br />{Environment.NewLine}%Order.BillingCity% %Order.BillingZipPostalCode%{Environment.NewLine}<br />{Environment.NewLine}%Order.BillingStateProvince% %Order.BillingCountry%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}%if (%Order.Shippable%) Shipping Address{Environment.NewLine}<br />{Environment.NewLine}%Order.ShippingFirstName% %Order.ShippingLastName%{Environment.NewLine}<br />{Environment.NewLine}%Order.ShippingAddress1%{Environment.NewLine}<br />{Environment.NewLine}%Order.ShippingAddress2%{Environment.NewLine}<br />{Environment.NewLine}%Order.ShippingCity% %Order.ShippingZipPostalCode%{Environment.NewLine}<br />{Environment.NewLine}%Order.ShippingStateProvince% %Order.ShippingCountry%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Shipping Method: %Order.ShippingMethod%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine} endif% %Order.Product(s)%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}%Store.FiscalInfo%{Environment.NewLine}</p>{Environment.NewLine}";

    //body seeded by plugin versions <= 1.02. Kept only so AddMessageTemplateAsync can recognise an
    //untouched legacy template and migrate it to DefaultTemplateBody; do not change this string
    protected static readonly string LegacyTemplateBody =
        "<p><a href=\"%Store.URL%\">%Store.Name%</a><br /><br />" +
        "Hello %Order.CustomerFullName%,<br /><br />" +
        "The status of your payment is: <strong>%Intesa.StatusName%</strong><br /><br />" +
        "Order Number: %Order.OrderNumber%<br /><br />" +
        "%Intesa.TransactionTable%<br /><br />" +
        "Billing address:<br />" +
        "%Order.CustomerFullName%<br />" +
        "%Order.BillingAddress1%<br />" +
        "%Order.BillingCity% %Order.BillingZipPostalCode%<br />" +
        "%Order.BillingCountry%<br /><br />" +
        "Thank you,<br />%Store.Name%</p>";

    //body seeded by plugin version 1.03. Kept only so AddMessageTemplateAsync can recognise an
    //untouched 1.03 template and migrate it to DefaultTemplateBody; do not change this string
    protected static readonly string LegacyTemplateBodyV103 =
        $"<p>{Environment.NewLine}<a href=\"%Store.URL%\">%Store.Name%</a>{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Hello %Order.CustomerFullName%,{Environment.NewLine}<br />{Environment.NewLine}Thanks for buying from <a href=\"%Store.URL%\">%Store.Name%</a>. The status of your payment is: <strong>%Intesa.StatusName%</strong>. Below is the summary of the order.{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Order Number: %Order.OrderNumber%{Environment.NewLine}<br />{Environment.NewLine}Order Details: <a target=\"_blank\" href=\"%Order.OrderURLForCustomer%\">%Order.OrderURLForCustomer%</a>{Environment.NewLine}<br />{Environment.NewLine}Date Ordered: %Order.CreatedOn%{Environment.NewLine}<br />{Environment.NewLine}Payment Method: %Order.PaymentMethod%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Payment Information{Environment.NewLine}<br />{Environment.NewLine}%Intesa.TransactionTable%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Billing Address{Environment.NewLine}<br />{Environment.NewLine}%Order.BillingFirstName% %Order.BillingLastName%{Environment.NewLine}<br />{Environment.NewLine}%Order.BillingAddress1%{Environment.NewLine}<br />{Environment.NewLine}%Order.BillingAddress2%{Environment.NewLine}<br />{Environment.NewLine}%Order.BillingCity% %Order.BillingZipPostalCode%{Environment.NewLine}<br />{Environment.NewLine}%Order.BillingStateProvince% %Order.BillingCountry%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}%if (%Order.Shippable%) Shipping Address{Environment.NewLine}<br />{Environment.NewLine}%Order.ShippingFirstName% %Order.ShippingLastName%{Environment.NewLine}<br />{Environment.NewLine}%Order.ShippingAddress1%{Environment.NewLine}<br />{Environment.NewLine}%Order.ShippingAddress2%{Environment.NewLine}<br />{Environment.NewLine}%Order.ShippingCity% %Order.ShippingZipPostalCode%{Environment.NewLine}<br />{Environment.NewLine}%Order.ShippingStateProvince% %Order.ShippingCountry%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Shipping Method: %Order.ShippingMethod%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine} endif% %Order.Product(s)%{Environment.NewLine}</p>{Environment.NewLine}";

    //every body this plugin has ever seeded. A template whose body still matches one of them
    //byte-for-byte was never edited by the merchant, so it is safe to replace with the current
    //default; anything else is a customization and is left untouched. Declared after the constants
    //it reads - static field initializers run in textual order
    protected static readonly string[] PreviousTemplateBodies = { LegacyTemplateBody, LegacyTemplateBodyV103 };

    protected readonly EmailAccountSettings _emailAccountSettings;
    protected readonly IEmailAccountService _emailAccountService;
    protected readonly IHttpContextAccessor _httpContextAccessor;
    protected readonly ILanguageService _languageService;
    protected readonly ILocalizationService _localizationService;
    protected readonly IMessageTemplateService _messageTemplateService;
    protected readonly IntesaPaymentSettings _intesaPaymentSettings;
    protected readonly IOrderTotalCalculationService _orderTotalCalculationService;
    protected readonly ISettingService _settingService;
    protected readonly IWebHelper _webHelper;
    protected readonly PaymentSettings _paymentSettings;
    protected readonly WidgetSettings _widgetSettings;

    #endregion

    #region Ctor

    public IntesaPaymentProcessor(EmailAccountSettings emailAccountSettings,
        IEmailAccountService emailAccountService,
        IHttpContextAccessor httpContextAccessor,
        ILanguageService languageService,
        ILocalizationService localizationService,
        IMessageTemplateService messageTemplateService,
        IntesaPaymentSettings intesaPaymentSettings,
        IOrderTotalCalculationService orderTotalCalculationService,
        ISettingService settingService,
        IWebHelper webHelper,
        PaymentSettings paymentSettings,
        WidgetSettings widgetSettings)
    {
        _emailAccountSettings = emailAccountSettings;
        _emailAccountService = emailAccountService;
        _httpContextAccessor = httpContextAccessor;
        _languageService = languageService;
        _localizationService = localizationService;
        _messageTemplateService = messageTemplateService;
        _intesaPaymentSettings = intesaPaymentSettings;
        _orderTotalCalculationService = orderTotalCalculationService;
        _settingService = settingService;
        _webHelper = webHelper;
        _paymentSettings = paymentSettings;
        _widgetSettings = widgetSettings;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Process a payment
    /// </summary>
    /// <param name="processPaymentRequest">Payment info required for an order processing</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the process payment result
    /// </returns>
    public Task<ProcessPaymentResult> ProcessPaymentAsync(ProcessPaymentRequest processPaymentRequest)
    {
        //nothing happens server-to-server at this stage; the order stays Pending
        //and the real work is done by the redirect + bank callback
        return Task.FromResult(new ProcessPaymentResult());
    }

    /// <summary>
    /// Post process payment (used by payment gateways that require redirecting to a third-party URL)
    /// </summary>
    /// <param name="postProcessPaymentRequest">Payment info required for an order processing</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public Task PostProcessPaymentAsync(PostProcessPaymentRequest postProcessPaymentRequest)
    {
        //redirect the browser to the plugin's own Redirect action keyed by the order GUID only;
        //amount/currency/oid are derived server-side from the order there, so nothing
        //security-relevant travels through the querystring
        var order = postProcessPaymentRequest.Order;
        var redirectUrl = $"{_webHelper.GetStoreLocation()}{IntesaDefaults.RedirectPath}?orderGuid={order.OrderGuid}";
        _httpContextAccessor.HttpContext.Response.Redirect(redirectUrl);

        return Task.CompletedTask;
    }

    /// <summary>
    /// Returns a value indicating whether payment method should be hidden during checkout
    /// </summary>
    /// <param name="cart">Shopping cart</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true - hide; false - display.
    /// </returns>
    public Task<bool> HidePaymentMethodAsync(IList<ShoppingCartItem> cart)
    {
        //hide until the gateway credentials are configured
        var notConfigured = string.IsNullOrWhiteSpace(_intesaPaymentSettings.ClientId) ||
                            string.IsNullOrWhiteSpace(_intesaPaymentSettings.StoreKey) ||
                            string.IsNullOrWhiteSpace(_intesaPaymentSettings.GatewayUrl);

        return Task.FromResult(notConfigured);
    }

    /// <summary>
    /// Gets additional handling fee
    /// </summary>
    /// <param name="cart">Shopping cart</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the additional handling fee
    /// </returns>
    public async Task<decimal> GetAdditionalHandlingFeeAsync(IList<ShoppingCartItem> cart)
    {
        return await _orderTotalCalculationService.CalculatePaymentAdditionalFeeAsync(cart,
            _intesaPaymentSettings.AdditionalFee, _intesaPaymentSettings.AdditionalFeePercentage);
    }

    /// <summary>
    /// Captures payment
    /// </summary>
    /// <param name="capturePaymentRequest">Capture payment request</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the capture payment result
    /// </returns>
    public Task<CapturePaymentResult> CaptureAsync(CapturePaymentRequest capturePaymentRequest)
    {
        return Task.FromResult(new CapturePaymentResult { Errors = new[] { "Capture method not supported" } });
    }

    /// <summary>
    /// Refunds a payment
    /// </summary>
    /// <param name="refundPaymentRequest">Request</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result
    /// </returns>
    public Task<RefundPaymentResult> RefundAsync(RefundPaymentRequest refundPaymentRequest)
    {
        return Task.FromResult(new RefundPaymentResult { Errors = new[] { "Refund method not supported" } });
    }

    /// <summary>
    /// Voids a payment
    /// </summary>
    /// <param name="voidPaymentRequest">Request</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result
    /// </returns>
    public Task<VoidPaymentResult> VoidAsync(VoidPaymentRequest voidPaymentRequest)
    {
        return Task.FromResult(new VoidPaymentResult { Errors = new[] { "Void method not supported" } });
    }

    /// <summary>
    /// Process recurring payment
    /// </summary>
    /// <param name="processPaymentRequest">Payment info required for an order processing</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the process payment result
    /// </returns>
    public Task<ProcessPaymentResult> ProcessRecurringPaymentAsync(ProcessPaymentRequest processPaymentRequest)
    {
        return Task.FromResult(new ProcessPaymentResult { Errors = new[] { "Recurring payment not supported" } });
    }

    /// <summary>
    /// Cancels a recurring payment
    /// </summary>
    /// <param name="cancelPaymentRequest">Request</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result
    /// </returns>
    public Task<CancelRecurringPaymentResult> CancelRecurringPaymentAsync(CancelRecurringPaymentRequest cancelPaymentRequest)
    {
        return Task.FromResult(new CancelRecurringPaymentResult { Errors = new[] { "Recurring payment not supported" } });
    }

    /// <summary>
    /// Gets a value indicating whether customers can complete a payment after order is placed but not completed (for redirection payment methods)
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result
    /// </returns>
    public Task<bool> CanRePostProcessPaymentAsync(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);

        //it's a redirection payment method, so the customer may retry the payment from the order
        //page while the order is still pending. Core (PaymentService.CanRePostProcessPaymentAsync)
        //checks these same conditions before calling the plugin; they are repeated here so the
        //plugin stays safe even when invoked directly
        var canRePost = _paymentSettings.AllowRePostingPayments &&
                        !order.Deleted &&
                        order.OrderStatus != OrderStatus.Cancelled &&
                        order.PaymentStatus == PaymentStatus.Pending;

        return Task.FromResult(canRePost);
    }

    /// <summary>
    /// Validate payment form
    /// </summary>
    /// <param name="form">The parsed form values</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the list of validating errors
    /// </returns>
    public Task<IList<string>> ValidatePaymentFormAsync(IFormCollection form)
    {
        return Task.FromResult<IList<string>>(new List<string>());
    }

    /// <summary>
    /// Get payment information
    /// </summary>
    /// <param name="form">The parsed form values</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the payment info holder
    /// </returns>
    public Task<ProcessPaymentRequest> GetPaymentInfoAsync(IFormCollection form)
    {
        return Task.FromResult(new ProcessPaymentRequest());
    }

    /// <summary>
    /// Gets a configuration page URL
    /// </summary>
    public override string GetConfigurationPageUrl()
    {
        return $"{_webHelper.GetStoreLocation()}Admin/PaymentIntesa/Configure";
    }

    /// <summary>
    /// Gets a type of a view component for displaying plugin in public store ("payment info" checkout step)
    /// </summary>
    /// <returns>View component type</returns>
    public Type GetPublicViewComponent()
    {
        return typeof(PaymentInfoViewComponent);
    }

    /// <summary>
    /// Gets widget zones where this widget should be rendered
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the widget zones
    /// </returns>
    public Task<IList<string>> GetWidgetZonesAsync()
    {
        return Task.FromResult<IList<string>>(new List<string>
        {
            PublicWidgetZones.Footer,
            AdminWidgetZones.StoreDetailsTop
        });
    }

    /// <summary>
    /// Gets a type of a view component for displaying widget
    /// </summary>
    /// <param name="widgetZone">Name of the widget zone</param>
    /// <returns>View component type</returns>
    public Type GetWidgetViewComponent(string widgetZone)
    {
        //the admin store-details zone gets the PIB/registration-number fields;
        //the public footer keeps the payment icons
        if (widgetZone == AdminWidgetZones.StoreDetailsTop)
            return typeof(StoreFiscalInfoViewComponent);

        return typeof(PaymentIconsViewComponent);
    }

    /// <summary>
    /// Registers every locale resource the plugin uses (English plus the Serbian overrides).
    /// Called from BOTH install and update so stores that already had the plugin pick new keys up
    /// on a version bump; AddOrUpdateLocaleResourceAsync is idempotent by design.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task AddLocaleResourcesAsync()
    {
        await _localizationService.AddOrUpdateLocaleResourceAsync(new Dictionary<string, string>
        {
            ["Plugins.Payments.Intesa.Fields.ClientId"] = "Client ID",
            ["Plugins.Payments.Intesa.Fields.ClientId.Hint"] = "The merchant identifier (clientid) issued by the bank.",
            ["Plugins.Payments.Intesa.Fields.StoreKey"] = "Store key",
            ["Plugins.Payments.Intesa.Fields.StoreKey.Hint"] = "The secret key used for request and response hashing. Never share it.",
            ["Plugins.Payments.Intesa.Fields.GatewayUrl"] = "Gateway URL",
            ["Plugins.Payments.Intesa.Fields.GatewayUrl.Hint"] = "The NestPay 3D gate URL. Paste the URL provided by the bank verbatim, including its exact casing (e.g. .../fim/est3Dgate). Test and production hosts differ.",
            ["Plugins.Payments.Intesa.Fields.TransactionType"] = "Transaction type",
            ["Plugins.Payments.Intesa.Fields.TransactionType.Hint"] = "Auth = immediate sale; PreAuth = pre-authorization (capture later via the Merchant Center).",
            ["Plugins.Payments.Intesa.Fields.HashAlgorithm"] = "Hash algorithm",
            ["Plugins.Payments.Intesa.Fields.HashAlgorithm.Hint"] = "The request hash version (ver2 or ver3), as agreed with the bank.",
            ["Plugins.Payments.Intesa.Fields.Language"] = "Language",
            ["Plugins.Payments.Intesa.Fields.Language.Hint"] = "The hosted payment page language code (e.g. en, sr, tr).",
            ["Plugins.Payments.Intesa.Fields.StoreType"] = "Store type",
            ["Plugins.Payments.Intesa.Fields.StoreType.Hint"] = "The gateway integration model. Keep the default 3d_pay_hosting unless the bank says otherwise.",
            ["Plugins.Payments.Intesa.Fields.CurrencyCode"] = "Currency code",
            ["Plugins.Payments.Intesa.Fields.CurrencyCode.Hint"] = "ISO 4217 code of the currency your merchant account at the bank is denominated in - alphabetic (e.g. RSD) or numeric (e.g. 941), both are accepted. Leave blank to charge in the primary store currency; when it resolves to a different published store currency, the order total is converted into it before posting.",
            ["Plugins.Payments.Intesa.Fields.RefreshTime"] = "Refresh time",
            ["Plugins.Payments.Intesa.Fields.RefreshTime.Hint"] = "Seconds before the gateway result page auto-redirects back to the store (0 disables sending the field).",
            ["Plugins.Payments.Intesa.Fields.Instalment"] = "Instalment",
            ["Plugins.Payments.Intesa.Fields.Instalment.Hint"] = "Instalment count. Leave blank for no instalments.",
            ["Plugins.Payments.Intesa.Fields.ShopUrl"] = "Shop URL",
            ["Plugins.Payments.Intesa.Fields.ShopUrl.Hint"] = "The URL of the 'back to order' button on the bank-hosted payment page. Leave blank to use the store address.",
            ["Plugins.Payments.Intesa.Fields.PassBillingInfo"] = "Pass billing and shipping info",
            ["Plugins.Payments.Intesa.Fields.PassBillingInfo.Hint"] = "Send the customer's billing and shipping name, address, email and phone to the gateway (improves 3-D Secure frictionless approval rates).",
            ["Plugins.Payments.Intesa.Fields.AdditionalFee"] = "Additional fee",
            ["Plugins.Payments.Intesa.Fields.AdditionalFee.Hint"] = "The additional fee charged to the customer when using this payment method.",
            ["Plugins.Payments.Intesa.Fields.AdditionalFeePercentage"] = "Additional fee. Use percentage",
            ["Plugins.Payments.Intesa.Fields.AdditionalFeePercentage.Hint"] = "Determines whether to apply a percentage additional fee to the order total. If not enabled, a fixed value is used.",
            ["Plugins.Payments.Intesa.Fields.CompanyPib"] = "PIB",
            ["Plugins.Payments.Intesa.Fields.CompanyPib.Hint"] = "Tax identification number (PIB) of the company that owns this store.",
            ["Plugins.Payments.Intesa.Fields.CompanyRegistrationNumber"] = "Company registration number",
            ["Plugins.Payments.Intesa.Fields.CompanyRegistrationNumber.Hint"] = "Company registration number (matični broj) as recorded in the business register.",
            //labels of the %Store.FiscalInfo% block rendered into the customer notification
            ["Plugins.Payments.Intesa.Email.CompanyPib"] = "PIB",
            ["Plugins.Payments.Intesa.Email.CompanyRegistrationNumber"] = "Company registration number",
            ["Plugins.Payments.Intesa.PaymentMethodDescription"] = "You will be redirected to the Banca Intesa payment page to complete the payment",
            ["Plugins.Payments.Intesa.PaymentInfo.Description"] = "After confirming the order you will be redirected to the secure Banca Intesa payment page to enter your card details.",
            ["Plugins.Payments.Intesa.Redirect.Title"] = "Redirecting to the bank...",
            ["Plugins.Payments.Intesa.Redirect.Continue"] = "Continue to payment",
            ["Plugins.Payments.Intesa.Landing.Title"] = "Completing your order...",
            ["Plugins.Payments.Intesa.Landing.Text"] = "Completing your order, please wait...",
            ["Plugins.Payments.Intesa.Landing.Continue"] = "Continue",
            ["Plugins.Payments.Intesa.Receipt.Title"] = "Payment result",
            ["Plugins.Payments.Intesa.Receipt.SuccessMessage"] = "Your payment has been successfully processed.",
            ["Plugins.Payments.Intesa.Receipt.FailMessage"] = "The payment was not completed. No amount has been charged.",
            ["Plugins.Payments.Intesa.Receipt.Column.Parameter"] = "Parameter",
            ["Plugins.Payments.Intesa.Receipt.Column.Description"] = "Description",
            ["Plugins.Payments.Intesa.Receipt.Column.Value"] = "Value",
            ["Plugins.Payments.Intesa.Receipt.Field.OrderId"] = "Order ID",
            ["Plugins.Payments.Intesa.Receipt.Field.AuthCode"] = "Authorization Code",
            ["Plugins.Payments.Intesa.Receipt.Field.Response"] = "Payment Status",
            ["Plugins.Payments.Intesa.Receipt.Field.ProcReturnCode"] = "Transaction Status Code",
            ["Plugins.Payments.Intesa.Receipt.Field.TrxDate"] = "Transaction Date",
            ["Plugins.Payments.Intesa.Receipt.Field.MdStatus"] = "Status code for the 3D transaction",
            ["Plugins.Payments.Intesa.Receipt.Field.ErrorMessage"] = "Error message",
            ["Plugins.Payments.Intesa.Receipt.NotAvailable"] = "-",
            //seller/customer info blocks on the receipt page (their PIB and registration-number
            //labels reuse the Plugins.Payments.Intesa.Email.* keys above)
            ["Plugins.Payments.Intesa.Receipt.Seller"] = "Seller",
            ["Plugins.Payments.Intesa.Receipt.Customer"] = "Customer",
            ["Plugins.Payments.Intesa.Receipt.Info.Address"] = "Address",
            ["Plugins.Payments.Intesa.Receipt.Info.Phone"] = "Phone",
            ["Plugins.Payments.Intesa.Receipt.Info.Email"] = "Email",
            ["Plugins.Payments.Intesa.Receipt.Home"] = "Go to home page",
            ["Plugins.Payments.Intesa.Receipt.OrderDetails"] = "Order details",
            ["Plugins.Payments.Intesa.TransactionStatus.Approved"] = "Payment approved",
            ["Plugins.Payments.Intesa.TransactionStatus.Declined"] = "Payment declined",
            ["Plugins.Payments.Intesa.TransactionStatus.ReconciliationFailed"] = "Payment verification failed",
            ["Plugins.Payments.Intesa.TransactionStatus.AlreadyPaid"] = "Payment already recorded",
            //NOT under the plugin's locale prefix (the admin message-template grid expects this exact
            //key shape), so UninstallAsync deletes it explicitly - the prefix sweep cannot catch it
            [$"Admin.ContentManagement.MessageTemplates.Description.{IntesaDefaults.TransactionStatusChangedCustomerNotification}"] = "This message template is used to notify a customer about the outcome of a Banca Intesa payment transaction"
        });

        //Serbian receipt-page and transaction-status translations for both scripts; the per-culture
        //overload is a no-op when no language with that culture is installed, so registering them is
        //always safe
        var serbianResources = new Dictionary<string, string>
        {
            ["Plugins.Payments.Intesa.Receipt.Title"] = "Rezultat plaćanja",
            ["Plugins.Payments.Intesa.Receipt.SuccessMessage"] = "Vaše plaćanje je uspešno obavljeno.",
            ["Plugins.Payments.Intesa.Receipt.FailMessage"] = "Plaćanje nije završeno. Nijedan iznos nije naplaćen.",
            ["Plugins.Payments.Intesa.Receipt.Column.Parameter"] = "Parametar",
            ["Plugins.Payments.Intesa.Receipt.Column.Description"] = "Opis",
            ["Plugins.Payments.Intesa.Receipt.Column.Value"] = "Vrednost",
            ["Plugins.Payments.Intesa.Receipt.Field.OrderId"] = "Broj narudžbine",
            ["Plugins.Payments.Intesa.Receipt.Field.AuthCode"] = "Autorizacioni kod",
            ["Plugins.Payments.Intesa.Receipt.Field.Response"] = "Status transakcije",
            ["Plugins.Payments.Intesa.Receipt.Field.ProcReturnCode"] = "Kod statusa transakcije",
            ["Plugins.Payments.Intesa.Receipt.Field.TrxDate"] = "Datum transakcije",
            ["Plugins.Payments.Intesa.Receipt.Field.MdStatus"] = "Statusni kod 3D transakcije",
            ["Plugins.Payments.Intesa.Receipt.Field.ErrorMessage"] = "Poruka o grešci",
            //seller/customer info blocks on the receipt page (their PIB and registration-number
            //labels reuse the Plugins.Payments.Intesa.Email.* keys registered below)
            ["Plugins.Payments.Intesa.Receipt.Seller"] = "Prodavac",
            ["Plugins.Payments.Intesa.Receipt.Customer"] = "Kupac",
            ["Plugins.Payments.Intesa.Receipt.Info.Address"] = "Adresa",
            ["Plugins.Payments.Intesa.Receipt.Info.Phone"] = "Telefon",
            ["Plugins.Payments.Intesa.Receipt.Info.Email"] = "Email",
            ["Plugins.Payments.Intesa.Receipt.Home"] = "Početna strana",
            ["Plugins.Payments.Intesa.Receipt.OrderDetails"] = "Detalji narudžbine",
            ["Plugins.Payments.Intesa.TransactionStatus.Approved"] = "Plaćanje odobreno",
            ["Plugins.Payments.Intesa.TransactionStatus.Declined"] = "Plaćanje odbijeno",
            ["Plugins.Payments.Intesa.TransactionStatus.ReconciliationFailed"] = "Provera plaćanja nije uspela",
            ["Plugins.Payments.Intesa.TransactionStatus.AlreadyPaid"] = "Plaćanje je već evidentirano"
        };
        foreach (var culture in new[] { "sr-Latn-RS", "sr-Cyrl-RS" })
            foreach (var (resourceName, resourceValue) in serbianResources)
                await _localizationService.AddOrUpdateLocaleResourceAsync(resourceName, resourceValue, culture);

        //Serbian translations of the store fiscal values - the admin store-details field names and
        //the labels of the %Store.FiscalInfo% email block. Registered
        //per installed language whose culture starts with "sr" - more robust than the hardcoded
        //culture list above, since it also covers e.g. a plain "sr-Latn" language
        var serbianFiscalResources = new Dictionary<string, string>
        {
            ["Plugins.Payments.Intesa.Fields.CompanyPib"] = "PIB",
            ["Plugins.Payments.Intesa.Fields.CompanyPib.Hint"] = "Poreski identifikacioni broj (PIB) firme koja je vlasnik ove prodavnice.",
            ["Plugins.Payments.Intesa.Fields.CompanyRegistrationNumber"] = "Matični broj",
            ["Plugins.Payments.Intesa.Fields.CompanyRegistrationNumber.Hint"] = "Matični broj firme kako je upisan u registar privrednih subjekata.",
            ["Plugins.Payments.Intesa.Email.CompanyPib"] = "PIB",
            ["Plugins.Payments.Intesa.Email.CompanyRegistrationNumber"] = "Matični broj"
        };
        foreach (var language in await _languageService.GetAllLanguagesAsync(showHidden: true))
        {
            if (language.LanguageCulture?.StartsWith("sr", StringComparison.InvariantCultureIgnoreCase) ?? false)
                await _localizationService.AddOrUpdateLocaleResourceAsync(serbianFiscalResources, language.Id);
        }
    }

    /// <summary>
    /// Seeds (or migrates) the "transaction status changed" customer message template. Called from BOTH
    /// install and update so stores that already had the plugin pick the template up on a version bump.
    /// The body is intentionally modelled on the core "OrderPlaced.CustomerNotification" template
    /// (see Nop.Services.Installation.InstallRequiredData) - same header, order number/details link/date,
    /// billing address, conditional shipping address and the %Order.Product(s)% table - with the payment
    /// status in the intro line and a "Payment Information" section (%Intesa.TransactionTable%) added.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task AddMessageTemplateAsync()
    {
        var existingTemplates = await _messageTemplateService.GetMessageTemplatesByNameAsync(IntesaDefaults.TransactionStatusChangedCustomerNotification);
        if (existingTemplates?.Any() ?? false)
        {
            //migration: templates seeded by earlier plugin versions carry an older body. If the merchant
            //never edited it (body still byte-equal to one of the previously seeded defaults) it is
            //upgraded to the current default; any customized template is left untouched so an owner's
            //edits survive updates
            foreach (var existingTemplate in existingTemplates)
            {
                if (!PreviousTemplateBodies.Contains(existingTemplate.Body, StringComparer.Ordinal))
                    continue;

                existingTemplate.Subject = DefaultTemplateSubject;
                existingTemplate.Body = DefaultTemplateBody;
                await _messageTemplateService.UpdateMessageTemplateAsync(existingTemplate);
            }

            return;
        }

        var emailAccount = await _emailAccountService.GetEmailAccountByIdAsync(_emailAccountSettings.DefaultEmailAccountId)
            ?? (await _emailAccountService.GetAllEmailAccountsAsync()).FirstOrDefault()
            ?? throw new Exception("Default email account cannot be loaded");

        await _messageTemplateService.InsertMessageTemplateAsync(new MessageTemplate
        {
            Name = IntesaDefaults.TransactionStatusChangedCustomerNotification,
            Subject = DefaultTemplateSubject,
            Body = DefaultTemplateBody,
            IsActive = true,
            EmailAccountId = emailAccount.Id
        });
    }

    /// <summary>
    /// Install the plugin
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public override async Task InstallAsync()
    {
        //settings
        var settings = new IntesaPaymentSettings
        {
            StoreType = "3d_pay_hosting",
            TransactionType = IntesaDefaults.TransactionTypes.Auth,
            HashAlgorithm = IntesaDefaults.HashAlgorithms.Ver2,
            Language = "sr",
            RefreshTime = 3
        };
        await _settingService.SaveSettingAsync(settings);

        //locales (English + the Serbian receipt/status translations for both scripts; the
        //per-culture overload is a no-op when no language with that culture is installed, so
        //registering them is always safe)
        await AddLocaleResourcesAsync();

        //customer notification message template
        await AddMessageTemplateAsync();

        //activate the payment-icons widget
        if (!_widgetSettings.ActiveWidgetSystemNames.Contains(IntesaDefaults.SystemName))
        {
            _widgetSettings.ActiveWidgetSystemNames.Add(IntesaDefaults.SystemName);
            await _settingService.SaveSettingAsync(_widgetSettings);
        }

        await base.InstallAsync();
    }

    /// <summary>
    /// Runs on the plugin-update path (triggered by a plugin.json version bump). Registers the
    /// locale resources and seeds/migrates the message template, so stores that already had the
    /// plugin pick them up; both steps are idempotent (an unmodified legacy template body is
    /// upgraded to the current default, a customized one is left alone).
    /// </summary>
    /// <param name="currentVersion">Current version of plugin</param>
    /// <param name="targetVersion">New version of plugin</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public override async Task UpdateAsync(string currentVersion, string targetVersion)
    {
        await AddLocaleResourcesAsync();
        await AddMessageTemplateAsync();

        await base.UpdateAsync(currentVersion, targetVersion);
    }

    /// <summary>
    /// Uninstall the plugin
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public override async Task UninstallAsync()
    {
        //settings
        await _settingService.DeleteSettingAsync<IntesaPaymentSettings>();

        //message template
        var messageTemplates = await _messageTemplateService.GetMessageTemplatesByNameAsync(IntesaDefaults.TransactionStatusChangedCustomerNotification);
        foreach (var messageTemplate in messageTemplates ?? new List<MessageTemplate>())
            await _messageTemplateService.DeleteMessageTemplateAsync(messageTemplate);

        //locales (every key registered by the plugin starts with this prefix, except the admin
        //message-template grid description, which lives outside it and is deleted explicitly)
        await _localizationService.DeleteLocaleResourcesAsync(IntesaDefaults.LocaleResourcesPrefix);
        await _localizationService.DeleteLocaleResourceAsync($"Admin.ContentManagement.MessageTemplates.Description.{IntesaDefaults.TransactionStatusChangedCustomerNotification}");

        //deactivate the payment-icons widget
        if (_widgetSettings.ActiveWidgetSystemNames.Contains(IntesaDefaults.SystemName))
        {
            _widgetSettings.ActiveWidgetSystemNames.Remove(IntesaDefaults.SystemName);
            await _settingService.SaveSettingAsync(_widgetSettings);
        }

        await base.UninstallAsync();
    }

    /// <summary>
    /// Gets a payment method description that will be displayed on checkout pages in the public store
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task<string> GetPaymentMethodDescriptionAsync()
    {
        return await _localizationService.GetResourceAsync("Plugins.Payments.Intesa.PaymentMethodDescription");
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets a value indicating whether capture is supported
    /// </summary>
    public bool SupportCapture => false;

    /// <summary>
    /// Gets a value indicating whether partial refund is supported
    /// </summary>
    public bool SupportPartiallyRefund => false;

    /// <summary>
    /// Gets a value indicating whether refund is supported
    /// </summary>
    public bool SupportRefund => false;

    /// <summary>
    /// Gets a value indicating whether void is supported
    /// </summary>
    public bool SupportVoid => false;

    /// <summary>
    /// Gets a recurring payment type of payment method
    /// </summary>
    public RecurringPaymentType RecurringPaymentType => RecurringPaymentType.NotSupported;

    /// <summary>
    /// Gets a payment method type
    /// </summary>
    public PaymentMethodType PaymentMethodType => PaymentMethodType.Redirection;

    /// <summary>
    /// Gets a value indicating whether we should display a payment information page for this plugin
    /// </summary>
    public bool SkipPaymentInfo => false;

    /// <summary>
    /// Gets a value indicating whether to hide this plugin on the widget list page in admin area
    /// </summary>
    public bool HideInWidgetList => false;

    #endregion
}
