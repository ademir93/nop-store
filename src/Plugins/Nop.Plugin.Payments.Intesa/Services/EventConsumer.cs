using Microsoft.AspNetCore.Http;
using Nop.Core.Http.Extensions;
using Nop.Plugin.Payments.Intesa.Models;
using Nop.Services.Common;
using Nop.Services.Events;
using Nop.Services.Stores;
using Nop.Web.Areas.Admin.Models.Stores;
using Nop.Web.Framework.Events;
using Nop.Web.Framework.Models;

namespace Nop.Plugin.Payments.Intesa.Services;

/// <summary>
/// Saves the PIB and company registration number posted from the admin store details form
/// (the fields are injected there by <see cref="Components.StoreFiscalInfoViewComponent"/>)
/// as generic attributes against the Store entity.
/// <para>
/// Consumers implementing <c>IConsumer&lt;T&gt;</c> are discovered and registered automatically by
/// nopCommerce's type finder (see NopStartup), so no manual DI registration is needed.
/// </para>
/// </summary>
public class EventConsumer : IConsumer<ModelReceivedEvent<BaseNopModel>>
{
    #region Fields

    protected readonly IGenericAttributeService _genericAttributeService;
    protected readonly IHttpContextAccessor _httpContextAccessor;
    protected readonly IStoreService _storeService;

    #endregion

    #region Ctor

    public EventConsumer(IGenericAttributeService genericAttributeService,
        IHttpContextAccessor httpContextAccessor,
        IStoreService storeService)
    {
        _genericAttributeService = genericAttributeService;
        _httpContextAccessor = httpContextAccessor;
        _storeService = storeService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Handle model received event
    /// </summary>
    /// <param name="eventMessage">Event message</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task HandleEventAsync(ModelReceivedEvent<BaseNopModel> eventMessage)
    {
        //only the admin store-details form is of interest. On the create page the event fires
        //before the action runs, i.e. before the entity exists (Id is still 0), so there is
        //nothing to attach the values to yet - the widget hides its fields there for the same reason
        if (eventMessage.Model is not StoreModel storeModel || storeModel.Id <= 0)
            return;

        var store = await _storeService.GetStoreByIdAsync(storeModel.Id);
        if (store == null)
            return;

        //save a value only when its form key was actually posted, so a POST that happens to bind
        //a StoreModel without rendering the injected fields can never blank the stored values
        var (pibKeyExists, pibValue) = await _httpContextAccessor.HttpContext.Request.TryGetFormValueAsync(nameof(StoreFiscalInfoModel.Pib));
        if (pibKeyExists)
            await _genericAttributeService.SaveAttributeAsync(store, IntesaDefaults.CompanyPibAttribute, pibValue.ToString());

        var (registrationNumberKeyExists, registrationNumberValue) = await _httpContextAccessor.HttpContext.Request.TryGetFormValueAsync(nameof(StoreFiscalInfoModel.CompanyRegistrationNumber));
        if (registrationNumberKeyExists)
            await _genericAttributeService.SaveAttributeAsync(store, IntesaDefaults.CompanyRegistrationNumberAttribute, registrationNumberValue.ToString());
    }

    #endregion
}
