using System.Text.Json.Serialization;

namespace Nop.Plugin.Shipping.Dexpress.Dtos;

/// <summary>
/// Represents the response of a Dexpress AddShipment request.
/// The exact response shape is NOT documented here, so it is modelled defensively:
/// the commonly-returned fields are mapped, and the raw response body is always captured
/// (see <see cref="RawResponse"/>) so nothing is lost when the shape differs.
/// </summary>
public class AddShipmentResponse
{
    /// <summary>
    /// Dexpress shipment id (Sm ID), when the courier returns one.
    /// </summary>
    [JsonPropertyName("SmID")]
    public int? SmID { get; set; }

    /// <summary>
    /// Tracking number as (re)assigned by Dexpress, when returned.
    /// </summary>
    [JsonPropertyName("TrackingNo")]
    public string TrackingNo { get; set; }

    /// <summary>
    /// Error code / message returned by Dexpress on a failed request, when returned.
    /// </summary>
    [JsonPropertyName("Error")]
    public string Error { get; set; }

    /// <summary>
    /// True when the HTTP call succeeded and no error body was detected. Set by the service, not serialized.
    /// </summary>
    [JsonIgnore]
    public bool IsSuccess { get; set; }

    /// <summary>
    /// Human-readable error detail populated by the service on failure. Not serialized.
    /// </summary>
    [JsonIgnore]
    public string ErrorMessage { get; set; }

    /// <summary>
    /// The raw response body string as received from Dexpress. Not serialized.
    /// </summary>
    [JsonIgnore]
    public string RawResponse { get; set; }
}
