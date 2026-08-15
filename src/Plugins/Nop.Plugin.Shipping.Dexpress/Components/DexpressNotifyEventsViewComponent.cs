using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Plugin.Shipping.Dexpress.Models;
using Nop.Plugin.Shipping.Dexpress.Services;
using Nop.Services.Localization;
using Nop.Web.Areas.Admin.Models.Orders;
using Nop.Web.Framework.Components;

namespace Nop.Plugin.Shipping.Dexpress.Components;

/// <summary>
/// Renders the list of D Express notify events for the current shipment's order.
/// Injected into the admin Shipment details page via the "admin_order_shipment_details_buttons" widget zone.
/// </summary>
public class DexpressNotifyEventsViewComponent : NopViewComponent
{
    protected readonly IDexpressService _dexpressService;
    protected readonly ILocalizationService _localizationService;
    protected readonly IWorkContext _workContext;

    public DexpressNotifyEventsViewComponent(IDexpressService dexpressService,
        ILocalizationService localizationService,
        IWorkContext workContext)
    {
        _dexpressService = dexpressService;
        _localizationService = localizationService;
        _workContext = workContext;
    }

    public async Task<IViewComponentResult> InvokeAsync(string widgetZone, object additionalData)
    {
        //the shipment-details widget zone forwards the page's ShipmentModel as additionalData
        if (additionalData is not ShipmentModel shipment)
            return Content(string.Empty);

        var events = await _dexpressService.GetNotifyEventsByOrderIdAsync(shipment.OrderId);
        var workingLanguage = await _workContext.GetWorkingLanguageAsync();

        var model = new DexpressShipmentButtonsModel
        {
            ShipmentId = shipment.Id,
            TrackingNumber = shipment.TrackingNumber
        };

        foreach (var notifyEvent in events)
        {
            //resolve the human-readable status name: locale resource for the current admin
            //working language, then the default English name, then the raw code
            //(same order as DexpressMessageService); unknown/non-numeric codes render as-is
            var statusName = notifyEvent.Code;
            if (DexpressStatusCodes.TryParse(notifyEvent.Code, out var code))
            {
                var name = await _localizationService.GetResourceAsync(
                    DexpressStatusCodes.GetLocaleKey(code), workingLanguage.Id, false, string.Empty, true);

                if (string.IsNullOrWhiteSpace(name))
                    name = DexpressStatusCodes.EnglishNames.TryGetValue(code, out var englishName)
                        ? englishName
                        : code.ToString(CultureInfo.InvariantCulture);

                statusName = $"{code.ToString(CultureInfo.InvariantCulture)}: {name}";
            }

            model.Events.Add(new DexpressNotifyEventModel
            {
                Id = notifyEvent.Id,
                NID = notifyEvent.NID,
                Code = notifyEvent.Code,
                StatusName = statusName,
                Cc = notifyEvent.Cc,
                RID = notifyEvent.RID,
                SID = notifyEvent.SID,
                Dt = notifyEvent.Dt,
                CreatedOnUtc = notifyEvent.CreatedOnUtc,
                Processed = notifyEvent.Processed
            });
        }

        return View("~/Plugins/Shipping.Dexpress/Areas/Admin/Views/Shared/Components/DexpressNotifyEvents/Default.cshtml", model);
    }
}
