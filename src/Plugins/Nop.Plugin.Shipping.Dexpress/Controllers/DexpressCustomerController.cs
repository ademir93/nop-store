using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Shipping.Dexpress.Services;
using Nop.Web.Controllers;

namespace Nop.Plugin.Shipping.Dexpress.Controllers;

/// <summary>
/// AJAX endpoints backing the municipality/town/street cascade rendered by
/// <see cref="Components.DexpressAddressFieldsViewComponent"/> in every public address form.
/// The address pages themselves are the CORE pages (My Account, checkout, one-page checkout);
/// persistence of the selected Dexpress location happens in <see cref="EventConsumer"/>.
/// </summary>
public class DexpressCustomerController : BasePublicController
{
    protected readonly IDexpressService _dexpressService;

    public DexpressCustomerController(IDexpressService dexpressService)
    {
        _dexpressService = dexpressService;
    }

    [HttpPost]
    public virtual async Task<IActionResult> GetTownsByMunicipalityId(int municipalityId)
    {
        var towns = await _dexpressService.GetTownsByMunicipalityIdAsync(municipalityId);
        var result = towns.Select(x => new { id = x.TId, name = x.Name, pttNo = x.PttNo }).ToList();
        return Json(result);
    }

    [HttpPost]
    public virtual async Task<IActionResult> GetStreetsByTownId(int townId)
    {
        var streets = await _dexpressService.GetStreetsByTownIdAsync(townId);
        var result = streets.Select(x => new { id = x.SId, name = x.Name }).ToList();
        return Json(result);
    }
}
