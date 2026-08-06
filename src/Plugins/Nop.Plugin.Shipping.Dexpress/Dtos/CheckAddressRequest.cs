using System.Text.Json.Serialization;

namespace Nop.Plugin.Shipping.Dexpress.Dtos;

/// <summary>
/// Represents an "AddressPoint" body for the Dexpress "data/checkaddress" request.
/// Used to validate the recipient address before an AddShipment is sent.
/// Field names/casing must match the API exactly - do NOT apply a camelCase policy
/// (the service serializes with <c>PropertyNamingPolicy = null</c>).
/// </summary>
public class CheckAddressRequest
{
    /// <summary>
    /// Receiver - name. Required. Max length 50.
    /// </summary>
    [JsonPropertyName("RName")]
    public string RName { get; set; }

    /// <summary>
    /// Receiver - street name. Required. Max length 50.
    /// </summary>
    [JsonPropertyName("RAddress")]
    public string RAddress { get; set; }

    /// <summary>
    /// Receiver - street number. Required. Max length 10.
    /// </summary>
    [JsonPropertyName("RAddressNum")]
    public string RAddressNum { get; set; }

    /// <summary>
    /// Receiver - additional description if needed. Optional. Max length 50.
    /// </summary>
    [JsonPropertyName("RAddressDesc")]
    public string RAddressDesc { get; set; }

    /// <summary>
    /// Receiver - town id. Required. Range inclusive [100000, 10000000].
    /// </summary>
    [JsonPropertyName("RTownID")]
    public int RTownID { get; set; }

    /// <summary>
    /// Receiver - contact name. Optional. Max length 50.
    /// </summary>
    [JsonPropertyName("RCName")]
    public string RCName { get; set; }

    /// <summary>
    /// Receiver - contact phone. Optional. Serbian format (381...).
    /// </summary>
    [JsonPropertyName("RCPhone")]
    public string RCPhone { get; set; }
}
