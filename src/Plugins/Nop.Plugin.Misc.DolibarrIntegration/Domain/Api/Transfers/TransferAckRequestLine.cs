using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;

/// <summary>
/// Represents a single line acknowledgement within a transfer ack request
/// </summary>
public class TransferAckRequestLine
{
    /// <summary>
    /// Gets or sets the transfer line id
    /// </summary>
    [JsonProperty("line_id")]
    public int LineId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this line was applied successfully on the nopCommerce side
    /// </summary>
    [JsonProperty("success")]
    public bool Success { get; set; }

    /// <summary>
    /// Gets or sets the mapped nopCommerce product id
    /// </summary>
    [JsonProperty("nop_product_id")]
    public int? NopProductId { get; set; }

    /// <summary>
    /// Gets or sets the mapped nopCommerce product attribute combination id
    /// </summary>
    [JsonProperty("nop_combination_id")]
    public int? NopCombinationId { get; set; }

    /// <summary>
    /// Gets or sets the line error message
    /// </summary>
    [JsonProperty("error")]
    public string Error { get; set; } = string.Empty;
}
