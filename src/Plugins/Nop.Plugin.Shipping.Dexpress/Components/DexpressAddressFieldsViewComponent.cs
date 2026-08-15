using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Shipping.Dexpress.Models;
using Nop.Plugin.Shipping.Dexpress.Services;
using Nop.Web.Framework.Components;
using Nop.Web.Models.Common;

namespace Nop.Plugin.Shipping.Dexpress.Components;

/// <summary>
/// Renders the Dexpress municipality/town/street cascading dropdowns inside every public
/// address form via the "address_bottom" widget zone, so the fields show up under any theme
/// (My Account add/edit, checkout billing/shipping, one-page checkout) without view overrides.
/// </summary>
public class DexpressAddressFieldsViewComponent : NopViewComponent
{
    protected readonly IDexpressService _dexpressService;

    public DexpressAddressFieldsViewComponent(IDexpressService dexpressService)
    {
        _dexpressService = dexpressService;
    }

    public async Task<IViewComponentResult> InvokeAsync(string widgetZone, object additionalData)
    {
        //the address_bottom zone forwards the surrounding form's AddressModel as additionalData
        if (additionalData is not AddressModel address)
            return Content(string.Empty);

        var model = new DexpressAddressFieldsModel
        {
            Municipalities = await _dexpressService.GetAllMunicipalitiesAsync(),

            //a disabled row is never rendered (nothing to hide), so "required" only matters
            //when the field is enabled - the view keeps required rows visible
            StreetAddress2Required = address.StreetAddress2Enabled && address.StreetAddress2Required,
            FaxRequired = address.FaxEnabled && address.FaxRequired
        };

        //editing an existing address: pre-select the Dexpress municipality/town/street stored
        //alongside it and server-render the dependent town/street options so they show up
        //selected; for a new address the dependent lists stay empty and are filled by the
        //AJAX cascade
        if (address.Id > 0)
        {
            var dexAddress = await _dexpressService.GetDexAddressByAddressIdAsync(address.Id);
            if (dexAddress != null)
            {
                model.MunicipalityId = dexAddress.MunicipalityId;
                model.TownId = dexAddress.TownId;
                model.StreetId = dexAddress.StreetId;
                model.Towns = (await _dexpressService.GetTownsByMunicipalityIdAsync(dexAddress.MunicipalityId)).ToList();
                model.Streets = (await _dexpressService.GetStreetsByTownIdAsync(dexAddress.TownId)).ToList();
            }
        }

        return View("~/Plugins/Shipping.Dexpress/Views/Shared/Components/DexpressAddressFields/Default.cshtml", model);
    }
}
