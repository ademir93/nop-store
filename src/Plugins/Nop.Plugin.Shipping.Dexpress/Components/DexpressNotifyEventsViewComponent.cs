using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Shipping.Dexpress.Models;
using Nop.Plugin.Shipping.Dexpress.Services;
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

    public DexpressNotifyEventsViewComponent(IDexpressService dexpressService)
    {
        _dexpressService = dexpressService;
    }

    public async Task<IViewComponentResult> InvokeAsync(string widgetZone, object additionalData)
    {
        //the shipment-details widget zone forwards the page's ShipmentModel as additionalData
        if (additionalData is not ShipmentModel shipment)
            return Content(string.Empty);

        var events = await _dexpressService.GetNotifyEventsByOrderIdAsync(shipment.OrderId);

        var model = new DexpressShipmentButtonsModel
        {
            ShipmentId = shipment.Id,
            TrackingNumber = shipment.TrackingNumber,
            Events = events
        };

        return View("~/Plugins/Shipping.Dexpress/Areas/Admin/Views/Shared/Components/DexpressNotifyEvents/Default.cshtml", model);
    }
}
