using Nop.Core;

namespace Nop.Plugin.Shipping.Dexpress.Domain;

/// <summary>
/// Records a single Dexpress API transaction (e.g. CheckAddress, AddShipment):
/// the request payload sent and the response received, for auditing/troubleshooting.
/// </summary>
public class DexpressApiLog : BaseEntity
{
    /// <summary>
    /// The related nopCommerce order id (0 when not tied to a specific order).
    /// </summary>
    public int OrderId { get; set; }

    /// <summary>
    /// The Dexpress operation this record describes, e.g. "CheckAddress" or "AddShipment".
    /// </summary>
    public string RequestType { get; set; }

    /// <summary>
    /// The full endpoint the request was sent to (e.g. "https://.../data/addshipment").
    /// </summary>
    public string Endpoint { get; set; }

    /// <summary>
    /// The exact JSON payload sent to Dexpress (the Basic-auth header is never stored).
    /// </summary>
    public string Payload { get; set; }

    /// <summary>
    /// The HTTP status code returned by Dexpress; null when the request failed before a response
    /// was received (e.g. a network exception).
    /// </summary>
    public int? ResponseStatusCode { get; set; }

    /// <summary>
    /// The raw response body received from Dexpress, or the exception message on transport failure.
    /// </summary>
    public string Response { get; set; }

    /// <summary>
    /// UTC timestamp when this transaction was recorded.
    /// </summary>
    public DateTime CreatedOnUtc { get; set; }
}
