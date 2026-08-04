using System.Text.Json.Serialization;

namespace Nop.Plugin.Shipping.Dexpress.Dtos;

/// <summary>
/// Represents a single package (paket) inside a Dexpress AddShipment request.
/// </summary>
public class AddShipmentPackage
{
    /// <summary>
    /// Package barcode. This is the tracking code generated from the plugin's number range.
    /// </summary>
    [JsonPropertyName("Code")]
    public string Code { get; set; }

    /// <summary>
    /// Package mass in grams. Omitted from the payload when null.
    /// </summary>
    [JsonPropertyName("Mass")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Mass { get; set; }
}
