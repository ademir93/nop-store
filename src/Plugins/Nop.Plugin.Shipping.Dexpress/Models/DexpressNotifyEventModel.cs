using Nop.Web.Framework.Models;

namespace Nop.Plugin.Shipping.Dexpress.Models;

/// <summary>
/// Row view model for a single D Express notify event shown in the
/// "View Shipping Events" popup on the admin Shipment details page.
/// Mirrors the raw <see cref="Domain.DexpressNotifyEvent"/> fields and adds
/// the human-readable, localized status name resolved from the raw code.
/// </summary>
public record DexpressNotifyEventModel : BaseNopModel
{
    /// <summary>Local id of the stored notify event.</summary>
    public int Id { get; set; }

    /// <summary>Notification event id (query param "nID").</summary>
    public string NID { get; set; }

    /// <summary>Raw status code as received from D Express (query param "code").</summary>
    public string Code { get; set; }

    /// <summary>Human-readable, localized status name resolved from <see cref="Code"/> (e.g. "3: Shipment picked-up by courier").</summary>
    public string StatusName { get; set; }

    /// <summary>Consignment / package code (query param "cc").</summary>
    public string Cc { get; set; }

    /// <summary>Reference id we sent on the shipment (query param "rID").</summary>
    public string RID { get; set; }

    /// <summary>D Express shipment id / SmID (query param "sID").</summary>
    public string SID { get; set; }

    /// <summary>Event datetime as received, raw/unparsed (query param "dt").</summary>
    public string Dt { get; set; }

    /// <summary>UTC timestamp when the event was received and stored.</summary>
    public DateTime CreatedOnUtc { get; set; }

    /// <summary>Whether the event has been matched/applied to the local shipment.</summary>
    public bool Processed { get; set; }
}
