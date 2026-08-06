using Nop.Core;

namespace Nop.Plugin.Shipping.Dexpress.Domain;

/// <summary>
/// A raw status-notification event received from D Express via the public "api/Notify" endpoint.
/// Per the D Express contract the event is stored verbatim on receipt (no interpretation);
/// matching it to a local shipment/order is a separate, later step - hence <see cref="Processed"/>.
/// </summary>
public class DexpressNotifyEvent : BaseEntity
{
    /// <summary>
    /// Consignment / package code (query param "cc").
    /// </summary>
    public string Cc { get; set; }

    /// <summary>
    /// Notification event id (query param "nID").
    /// </summary>
    public string NID { get; set; }

    /// <summary>
    /// Status code (query param "code"); matches an ID in the D Express statuses list.
    /// Stored as a string so the raw value is never lost or misinterpreted.
    /// </summary>
    public string Code { get; set; }

    /// <summary>
    /// Reference id we sent on the shipment (query param "rID"); typically the order reference.
    /// </summary>
    public string RID { get; set; }

    /// <summary>
    /// D Express shipment id / SmID (query param "sID").
    /// </summary>
    public string SID { get; set; }

    /// <summary>
    /// Event datetime as received, stored raw/unparsed (query param "dt").
    /// </summary>
    public string Dt { get; set; }

    /// <summary>
    /// UTC timestamp when this event was received and stored.
    /// </summary>
    public DateTime CreatedOnUtc { get; set; }

    /// <summary>
    /// False until the event has been matched/applied to the local shipment (the later step).
    /// </summary>
    public bool Processed { get; set; }
}
