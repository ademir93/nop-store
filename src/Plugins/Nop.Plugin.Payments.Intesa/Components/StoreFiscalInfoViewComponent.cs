using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Payments.Intesa.Models;
using Nop.Services.Common;
using Nop.Services.Stores;
using Nop.Web.Areas.Admin.Models.Stores;
using Nop.Web.Framework.Components;

namespace Nop.Plugin.Payments.Intesa.Components;

/// <summary>
/// Renders the PIB and company registration number fields on the admin store details page.
/// Injected via the "admin_store_details_top" widget zone; the values live as generic
/// attributes against the Store entity (saved by <see cref="Services.EventConsumer"/>).
/// </summary>
public class StoreFiscalInfoViewComponent : NopViewComponent
{
    #region Fields

    protected readonly IGenericAttributeService _genericAttributeService;
    protected readonly IStoreService _storeService;

    #endregion

    #region Ctor

    public StoreFiscalInfoViewComponent(IGenericAttributeService genericAttributeService,
        IStoreService storeService)
    {
        _genericAttributeService = genericAttributeService;
        _storeService = storeService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Invoke the widget view component
    /// </summary>
    /// <param name="widgetZone">Widget zone</param>
    /// <param name="additionalData">Additional data</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the view component result
    /// </returns>
    public async Task<IViewComponentResult> InvokeAsync(string widgetZone, object additionalData)
    {
        //the store-details widget zone forwards the page's StoreModel as additionalData
        if (additionalData is not StoreModel storeModel)
            return Content(string.Empty);

        //on the create page the store has no Id yet, and the companion consumer cannot save
        //either (ModelReceivedEvent fires before the action runs, i.e. before the entity
        //exists), so the fields only appear once the store has been saved once - the same
        //behaviour as Avalara's entity-use-code field
        if (storeModel.Id == 0)
            return Content(string.Empty);

        var store = await _storeService.GetStoreByIdAsync(storeModel.Id);
        if (store == null)
            return Content(string.Empty);

        var model = new StoreFiscalInfoModel
        {
            StoreId = store.Id,
            Pib = await _genericAttributeService.GetAttributeAsync<string>(store, IntesaDefaults.CompanyPibAttribute),
            CompanyRegistrationNumber = await _genericAttributeService.GetAttributeAsync<string>(store, IntesaDefaults.CompanyRegistrationNumberAttribute)
        };

        return View("~/Plugins/Payments.Intesa/Areas/Admin/Views/Shared/Components/StoreFiscalInfo/Default.cshtml", model);
    }

    #endregion
}
