using Nop.Core.Domain.Messages;
using Nop.Services.Events;

namespace Nop.Plugin.Payments.Intesa.Infrastructure;

/// <summary>
/// Publishes the plugin's message tokens to the admin message-template editor's allowed-token list,
/// so they show up alongside the core tokens when editing the customer notification template.
/// <para>
/// Consumers implementing <c>IConsumer&lt;T&gt;</c> are discovered and registered automatically by
/// nopCommerce's type finder (see NopStartup), so no manual DI registration is needed.
/// </para>
/// </summary>
public class IntesaTokensEventConsumer : IConsumer<AdditionalTokensAddedEvent>
{
    #region Methods

    /// <summary>
    /// Handle event
    /// </summary>
    /// <param name="eventMessage">Event</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public Task HandleEventAsync(AdditionalTokensAddedEvent eventMessage)
    {
        eventMessage.AddTokens(
            "%Intesa.TransactionId%",
            "%Intesa.Oid%",
            "%Intesa.Status%",
            "%Intesa.StatusName%",
            "%Intesa.AuthCode%",
            "%Intesa.Response%",
            "%Intesa.ProcReturnCode%",
            "%Intesa.MdStatus%",
            "%Intesa.TrxDate%",
            "%Intesa.Amount%",
            "%Intesa.Currency%",
            "%Intesa.CurrencyNumeric%",
            "%Intesa.MaskedPan%",
            "%Intesa.CardBrand%",
            "%Intesa.ErrorMessage%",
            "%Intesa.CreatedOn%",
            "%Intesa.TransactionTable%",
            //store fiscal identification, added by IntesaMessageService alongside the core store
            //tokens - "Store."-prefixed because they describe the merchant, like %Store.CompanyVat%
            "%Store.CompanyPib%",
            "%Store.CompanyRegistrationNumber%",
            "%Store.FiscalInfo%");

        return Task.CompletedTask;
    }

    #endregion
}
