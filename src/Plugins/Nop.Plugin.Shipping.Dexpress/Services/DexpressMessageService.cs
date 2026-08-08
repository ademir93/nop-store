using System.Globalization;
using Nop.Core;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Messages;
using Nop.Core.Domain.Orders;
using Nop.Core.Events;
using Nop.Plugin.Shipping.Dexpress.Domain;
using Nop.Services.Affiliates;
using Nop.Services.Catalog;
using Nop.Services.Common;
using Nop.Services.Customers;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.Orders;
using Nop.Services.Stores;

namespace Nop.Plugin.Shipping.Dexpress.Services;

/// <summary>
/// Plugin-local workflow message service. It subclasses the core service rather than replacing the
/// registered <see cref="IWorkflowMessageService"/> so the plugin can add its own notification
/// without changing the behaviour of any core message, and so it inherits the whole token/queue
/// pipeline (email account resolution, language fallbacks, tokenizer, queued email) for free.
/// </summary>
public class DexpressMessageService : WorkflowMessageService
{
    #region Ctor

    public DexpressMessageService(CommonSettings commonSettings,
        EmailAccountSettings emailAccountSettings,
        IAddressService addressService,
        IAffiliateService affiliateService,
        ICustomerService customerService,
        IEmailAccountService emailAccountService,
        IEventPublisher eventPublisher,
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
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Adds the D Express specific tokens. The raw event values are passed through untouched
    /// (the code and the event datetime are stored verbatim on receipt), so what the customer reads
    /// is exactly what the carrier reported; only the human-readable label is resolved for them.
    /// </summary>
    protected virtual async Task AddDexpressStatusTokensAsync(IList<Token> tokens, DexpressNotifyEvent notifyEvent, int statusCode, string statusName)
    {
        tokens.Add(new Token("Dexpress.StatusCode", statusCode));
        tokens.Add(new Token("Dexpress.StatusName", statusName));
        tokens.Add(new Token("Dexpress.ShipmentCode", notifyEvent.Cc));
        tokens.Add(new Token("Dexpress.ShipmentId", notifyEvent.SID));
        tokens.Add(new Token("Dexpress.EventDate", notifyEvent.Dt));

        //event notification
        await _eventPublisher.EntityTokensAddedAsync(notifyEvent, tokens);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Sends the "D Express shipment status changed" message to the customer.
    /// </summary>
    /// <param name="order">The order the notify event was matched to</param>
    /// <param name="notifyEvent">The raw notify event received from D Express</param>
    /// <param name="statusCode">Parsed D Express status code</param>
    /// <param name="languageId">Language identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the queued email identifiers
    /// </returns>
    public virtual async Task<IList<int>> SendShipmentStatusChangedCustomerNotificationAsync(
        Order order, DexpressNotifyEvent notifyEvent, int statusCode, int languageId)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(notifyEvent);

        //the billing address carries the customer-facing email, and it has to be checked BEFORE any token
        //is built: core's AddOrderTokensAsync dereferences the billing address unconditionally, so an order
        //whose BillingAddressId points at a deleted row would throw there instead of skipping a send that
        //could never be delivered anyway
        var billingAddress = await _addressService.GetAddressByIdAsync(order.BillingAddressId);
        if (string.IsNullOrWhiteSpace(billingAddress?.Email))
            return new List<int>();

        var store = await _storeService.GetStoreByIdAsync(order.StoreId) ?? await _storeContext.GetCurrentStoreAsync();
        languageId = await EnsureLanguageIsActiveAsync(languageId, store.Id);

        var messageTemplates = await GetActiveMessageTemplatesAsync(DexpressDefaults.SHIPMENT_STATUS_CHANGED_CUSTOMER_NOTIFICATION, store.Id);
        if (!messageTemplates.Any())
            return new List<int>();

        //resolved here rather than by the caller so the label follows the SAME language the rest of the
        //email is rendered in - EnsureLanguageIsActiveAsync may have replaced an unpublished/invalid
        //customer language with the store default, which would otherwise leave an English status inside
        //an otherwise translated message
        var statusName = await _localizationService.GetResourceAsync(
            DexpressStatusCodes.GetLocaleKey(statusCode), languageId, false, string.Empty, true);

        if (string.IsNullOrWhiteSpace(statusName))
            statusName = DexpressStatusCodes.EnglishNames.TryGetValue(statusCode, out var englishName)
                ? englishName
                : statusCode.ToString(CultureInfo.InvariantCulture);

        //tokens
        var commonTokens = new List<Token>();
        await _messageTokenProvider.AddOrderTokensAsync(commonTokens, order, languageId);
        await _messageTokenProvider.AddCustomerTokensAsync(commonTokens, order.CustomerId);
        await AddDexpressStatusTokensAsync(commonTokens, notifyEvent, statusCode, statusName);

        var queuedEmailIds = await messageTemplates.SelectAwait(async messageTemplate =>
        {
            //email account
            var emailAccount = await GetEmailAccountOfMessageTemplateAsync(messageTemplate, languageId);

            var tokens = new List<Token>(commonTokens);
            await _messageTokenProvider.AddStoreTokensAsync(tokens, store, emailAccount, languageId);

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
