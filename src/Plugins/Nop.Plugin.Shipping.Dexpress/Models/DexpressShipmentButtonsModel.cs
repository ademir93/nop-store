using Nop.Plugin.Shipping.Dexpress.Domain;

namespace Nop.Plugin.Shipping.Dexpress.Models;

/// <summary>
/// View model for the D Express shipment-details buttons widget
/// (rendered in <c>AdminWidgetZones.OrderShipmentDetailsButtons</c>).
/// Carries the current shipment's id/tracking number alongside its notify events.
/// </summary>
public class DexpressShipmentButtonsModel
{
    public DexpressShipmentButtonsModel()
    {
        Events = new List<DexpressNotifyEvent>();
    }

    /// <summary>Local shipment id (used to route the Print label action).</summary>
    public int ShipmentId { get; set; }

    /// <summary>Tracking number stored on the shipment (empty when none assigned yet).</summary>
    public string TrackingNumber { get; set; }

    /// <summary>D Express notify events matched to this shipment's order.</summary>
    public IList<DexpressNotifyEvent> Events { get; set; }
}
