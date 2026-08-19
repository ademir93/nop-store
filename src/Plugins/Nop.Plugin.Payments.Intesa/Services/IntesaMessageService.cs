using System.Net;
using System.Text;
using Nop.Core;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Messages;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Stores;
using Nop.Core.Events;
using Nop.Plugin.Payments.Intesa.Domain;
using Nop.Services.Affiliates;
using Nop.Services.Catalog;
using Nop.Services.Common;
using Nop.Services.Customers;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.Orders;
using Nop.Services.Stores;

namespace Nop.Plugin.Payments.Intesa.Services;

/// <summary>
/// Plugin-local workflow message service. It subclasses the core service rather than replacing the
/// registered <see cref="IWorkflowMessageService"/> so the plugin can add its own notification
/// without changing the behaviour of any core message, and so it inherits the whole token/queue
/// pipeline (email account resolution, language fallbacks, tokenizer, queued email) for free.
/// </summary>
public class IntesaMessageService : WorkflowMessageService
{
    #region Fields

    //not a base-class dependency: the store fiscal values live as generic attributes against the
    //Store entity (written by the admin store-details widget), so this service reads them itself
    protected readonly IGenericAttributeService _genericAttributeService;

    #endregion

    #region Ctor

    public IntesaMessageService(CommonSettings commonSettings,
        EmailAccountSettings emailAccountSettings,
        IAddressService addressService,
        IAffiliateService affiliateService,
        ICustomerService customerService,
        IEmailAccountService emailAccountService,
        IEventPublisher eventPublisher,
        IGenericAttributeService genericAttributeService,
        ILanguageService languageService,
        ILocalizationService localizationService,
        IMessageTemplateService messageTemplateService,
        IMessageTokenProvider messageTokenProvider,
        IOrderService orderService,
        IProductService productService,
        IQueuedEmailService queuedEmailService,
        IStoreContext storeContext,
        IStoreService storeService,
        ITokenizer tokenizer,
        MessagesSettings messagesSettings)
        : base(commonSettings,
            emailAccountSettings,
            addressService,
            affiliateService,
            customerService,
            emailAccountService,
            eventPublisher,
            languageService,
            localizationService,
            messageTemplateService,
            messageTokenProvider,
            orderService,
            productService,
            queuedEmailService,
            storeContext,
            storeService,
            tokenizer,
            messagesSettings)
    {
        _genericAttributeService = genericAttributeService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Renders the transaction as an inline-styled HTML table mirroring the receipt page
    /// (Views/Receipt.cshtml): the literal NestPay parameter name, its localized description and the
    /// value ("-" when empty), with the ErrMsg row appended only for an unsuccessful transaction
    /// that actually carries an error text. Inline styles only: email clients ignore stylesheets.
    /// </summary>
    /// <param name="transaction">The recorded transaction</param>
    /// <param name="languageId">Language identifier the labels are resolved in</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the HTML table markup
    /// </returns>
    protected virtual async Task<string> BuildTransactionTableAsync(IntesaTransaction transaction, int languageId)
    {
        //resolved with the message language so the table follows the language the rest of the email
        //is rendered in; the defaults keep the table usable even when a resource is missing
        async Task<string> resourceAsync(string keySuffix, string defaultValue) =>
            await _localizationService.GetResourceAsync($"{IntesaDefaults.LocaleResourcesPrefix}.Receipt.{keySuffix}", languageId, false, defaultValue, true);

        var parameterHeader = await resourceAsync("Column.Parameter", "Parameter");
        var descriptionHeader = await resourceAsync("Column.Description", "Description");
        var valueHeader = await resourceAsync("Column.Value", "Value");
        var notAvailable = await resourceAsync("NotAvailable", "-");

        //the same rows, in the same order, as the receipt page
        var rows = new List<(string Parameter, string Description, string Value)>
        {
            ("order ID", await resourceAsync("Field.OrderId", "Order ID"), transaction.Oid),
            ("AuthCode", await resourceAsync("Field.AuthCode", "Authorization Code"), transaction.AuthCode),
            ("Response", await resourceAsync("Field.Response", "Payment Status"), transaction.Response),
            ("ProcReturnCode", await resourceAsync("Field.ProcReturnCode", "Transaction Status Code"), transaction.ProcReturnCode),
            ("EXTRA.TRXDATE", await resourceAsync("Field.TrxDate", "Transaction Date"), transaction.TrxDate),
            ("mdStatus", await resourceAsync("Field.MdStatus", "Status code for the 3D transaction"), transaction.MdStatus)
        };

        //same conditional as the receipt page: the error row only for a failed attempt with an error text
        var errorMessage = !string.IsNullOrEmpty(transaction.ErrMsg) ? transaction.ErrMsg : transaction.MdErrorMsg;
        if (!transaction.Success && !string.IsNullOrEmpty(errorMessage))
            rows.Add(("ErrMsg", await resourceAsync("Field.ErrorMessage", "Error message"), errorMessage));

        const string cellStyle = "border:1px solid #ddd;padding:6px 10px;text-align:left;";

        var table = new StringBuilder();
        table.AppendLine("<table style=\"border-collapse:collapse;border:1px solid #ddd;\">");
        table.AppendLine("<thead><tr>");
        table.AppendLine($"<th style=\"{cellStyle}\">{WebUtility.HtmlEncode(parameterHeader)}</th>");
        table.AppendLine($"<th style=\"{cellStyle}\">{WebUtility.HtmlEncode(descriptionHeader)}</th>");
        table.AppendLine($"<th style=\"{cellStyle}\">{WebUtility.HtmlEncode(valueHeader)}</th>");
        table.AppendLine("</tr></thead>");
        table.AppendLine("<tbody>");
        foreach (var (parameter, description, value) in rows)
        {
            table.AppendLine("<tr>");
            table.AppendLine($"<td style=\"{cellStyle}\">{WebUtility.HtmlEncode(parameter)}</td>");
            table.AppendLine($"<td style=\"{cellStyle}\">{WebUtility.HtmlEncode(description)}</td>");
            table.AppendLine($"<td style=\"{cellStyle}\">{WebUtility.HtmlEncode(string.IsNullOrEmpty(value) ? notAvailable : value)}</td>");
            table.AppendLine("</tr>");
        }
        table.AppendLine("</tbody>");
        table.AppendLine("</table>");

        return table.ToString();
    }

    /// <summary>
    /// Renders the store's fiscal identification (PIB and company registration number) as a small
    /// inline-styled HTML block, one labelled line per value that is actually recorded. Returns an
    /// empty string when neither is set, so a template carrying the token stays clean until the
    /// merchant fills the fields in. Inline styles only: email clients ignore stylesheets.
    /// </summary>
    /// <param name="pib">The tax identification number recorded on the store, if any</param>
    /// <param name="registrationNumber">The company registration number recorded on the store, if any</param>
    /// <param name="languageId">Language identifier the labels are resolved in</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the HTML block markup, or an empty string
    /// </returns>
    protected virtual async Task<string> BuildStoreFiscalInfoAsync(string pib, string registrationNumber, int languageId)
    {
        if (string.IsNullOrWhiteSpace(pib) && string.IsNullOrWhiteSpace(registrationNumber))
            return string.Empty;

        //resolved with the message language so the labels follow the language the rest of the email
        //is rendered in; the defaults keep the block usable even when a resource is missing
        async Task<string> resourceAsync(string keySuffix, string defaultValue) =>
            await _localizationService.GetResourceAsync($"{IntesaDefaults.LocaleResourcesPrefix}.Email.{keySuffix}", languageId, false, defaultValue, true);

        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(pib))
            lines.Add($"{WebUtility.HtmlEncode(await resourceAsync("CompanyPib", "PIB"))}: {WebUtility.HtmlEncode(pib.Trim())}");
        if (!string.IsNullOrWhiteSpace(registrationNumber))
            lines.Add($"{WebUtility.HtmlEncode(await resourceAsync("CompanyRegistrationNumber", "Company registration number"))}: {WebUtility.HtmlEncode(registrationNumber.Trim())}");

        return $"<div style=\"color:#666666;font-size:12px;line-height:18px;\">{string.Join("<br />", lines)}</div>";
    }

    /// <summary>
    /// Adds the store fiscal tokens: the two raw values, for a merchant who wants to place them
    /// by hand, plus the ready-made block the seeded template uses. Named under the "Store."
    /// prefix because they describe the merchant, next to core's %Store.CompanyVat%.
    /// </summary>
    /// <param name="tokens">The token list to fill</param>
    /// <param name="store">The store the notification is sent for</param>
    /// <param name="languageId">Language identifier the localized labels are resolved in</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task AddStoreFiscalTokensAsync(IList<Token> tokens, Store store, int languageId)
    {
        var pib = await _genericAttributeService.GetAttributeAsync<string>(store, IntesaDefaults.CompanyPibAttribute);
        var registrationNumber = await _genericAttributeService.GetAttributeAsync<string>(store, IntesaDefaults.CompanyRegistrationNumberAttribute);

        tokens.Add(new Token("Store.CompanyPib", pib));
        tokens.Add(new Token("Store.CompanyRegistrationNumber", registrationNumber));
        //never HTML-encoded: the token IS markup (its values are encoded while building it)
        tokens.Add(new Token("Store.FiscalInfo", await BuildStoreFiscalInfoAsync(pib, registrationNumber, languageId), true));
    }

    /// <summary>
    /// Adds the Intesa transaction tokens. The raw gateway values are passed through untouched
    /// (they were authenticated by the response hash and stored verbatim), so what the customer
    /// reads is exactly what the bank reported; only the status label and the table field
    /// descriptions are localized for them.
    /// </summary>
    /// <param name="tokens">The token list to fill</param>
    /// <param name="transaction">The recorded transaction</param>
    /// <param name="status">The terminal transaction status</param>
    /// <param name="languageId">Language identifier the localized tokens are resolved in</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task AddIntesaTransactionTokensAsync(IList<Token> tokens, IntesaTransaction transaction, IntesaTransactionStatus status, int languageId)
    {
        //resolved here rather than by the caller so the label follows the SAME language the rest of
        //the email is rendered in - EnsureLanguageIsActiveAsync may have replaced an
        //unpublished/invalid customer language with the store default
        var statusName = await _localizationService.GetResourceAsync(
            $"{IntesaDefaults.LocaleResourcesPrefix}.TransactionStatus.{status}", languageId, false, status.ToString(), true);
        if (string.IsNullOrWhiteSpace(statusName))
            statusName = status.ToString();

        tokens.Add(new Token("Intesa.TransactionId", transaction.TransId));
        tokens.Add(new Token("Intesa.Oid", transaction.Oid));
        tokens.Add(new Token("Intesa.Status", status.ToString()));
        tokens.Add(new Token("Intesa.StatusName", statusName));
        tokens.Add(new Token("Intesa.AuthCode", transaction.AuthCode));
        tokens.Add(new Token("Intesa.Response", transaction.Response));
        tokens.Add(new Token("Intesa.ProcReturnCode", transaction.ProcReturnCode));
        tokens.Add(new Token("Intesa.MdStatus", transaction.MdStatus));
        tokens.Add(new Token("Intesa.TrxDate", transaction.TrxDate));
        tokens.Add(new Token("Intesa.Amount", transaction.Amount));
        //the wire value is the ISO numeric code (e.g. "941"); reverse-map it through the plugin's
        //single currency table so the customer reads "RSD", keeping the raw echo available too
        tokens.Add(new Token("Intesa.Currency", IntesaService.GetAlphaCurrencyCode(transaction.Currency) ?? transaction.Currency));
        tokens.Add(new Token("Intesa.CurrencyNumeric", transaction.Currency));
        tokens.Add(new Token("Intesa.MaskedPan", transaction.MaskedPan));
        tokens.Add(new Token("Intesa.CardBrand", transaction.CardBrand));
        tokens.Add(new Token("Intesa.ErrorMessage", !string.IsNullOrEmpty(transaction.ErrMsg) ? transaction.ErrMsg : transaction.MdErrorMsg));
        tokens.Add(new Token("Intesa.CreatedOn", transaction.CreatedOnUtc));
        //never HTML-encoded: the token IS markup (its cell values are encoded while building it)
        tokens.Add(new Token("Intesa.TransactionTable", await BuildTransactionTableAsync(transaction, languageId), true));

        //event notification
        await _eventPublisher.EntityTokensAddedAsync(transaction, tokens);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Sends the "Intesa transaction status changed" message to the customer.
    /// </summary>
    /// <param name="order">The order the callback was matched to</param>
    /// <param name="transaction">The recorded transaction</param>
    /// <param name="status">The terminal transaction status</param>
    /// <param name="languageId">Language identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the queued email identifiers
    /// </returns>
    public virtual async Task<IList<int>> SendTransactionStatusChangedCustomerNotificationAsync(
        Order order, IntesaTransaction transaction, IntesaTransactionStatus status, int languageId)
    {
        //null-guard rather than throw: this runs inside the payment callback path, which must never fail
        if (order == null || transaction == null)
            return new List<int>();

        var store = await _storeService.GetStoreByIdAsync(order.StoreId) ?? await _storeContext.GetCurrentStoreAsync();
        languageId = await EnsureLanguageIsActiveAsync(languageId, store.Id);

        var messageTemplates = await GetActiveMessageTemplatesAsync(IntesaDefaults.TransactionStatusChangedCustomerNotification, store.Id);
        if (!messageTemplates.Any())
            return new List<int>();

        //the billing address carries the customer-facing email, and it has to be checked BEFORE any token
        //is built: core's AddOrderTokensAsync dereferences the billing address unconditionally, so an order
        //whose BillingAddressId points at a deleted row would throw there instead of skipping a send that
        //could never be delivered anyway
        var billingAddress = await _addressService.GetAddressByIdAsync(order.BillingAddressId);
        if (string.IsNullOrWhiteSpace(billingAddress?.Email))
            return new List<int>();

        //tokens
        var commonTokens = new List<Token>();
        await _messageTokenProvider.AddOrderTokensAsync(commonTokens, order, languageId);
        await _messageTokenProvider.AddCustomerTokensAsync(commonTokens, order.CustomerId);
        await AddIntesaTransactionTokensAsync(commonTokens, transaction, status, languageId);

        var queuedEmailIds = await messageTemplates.SelectAwait(async messageTemplate =>
        {
            //email account
            var emailAccount = await GetEmailAccountOfMessageTemplateAsync(messageTemplate, languageId);

            var tokens = new List<Token>(commonTokens);
            await _messageTokenProvider.AddStoreTokensAsync(tokens, store, emailAccount, languageId);
            await AddStoreFiscalTokensAsync(tokens, store, languageId);

            //event notification
            await _eventPublisher.MessageTokensAddedAsync(messageTemplate, tokens);

            var toEmail = billingAddress.Email;
            var toName = $"{billingAddress.FirstName} {billingAddress.LastName}";

            return await SendNotificationAsync(messageTemplate, emailAccount, languageId, tokens, toEmail, toName);
        }).ToListAsync();

        return queuedEmailIds.Where(id => id > 0).ToList();
    }

    #endregion
}
