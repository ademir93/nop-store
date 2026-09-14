using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Sales;

/// <summary>
/// Represents a per-line result reported back for a sold line
/// </summary>
public class SalesSyncResponseLine
{
    /// <summary>
    /// Gets or sets nopCommerce's own order item id this result refers to
    /// </summary>
    [JsonProperty("nop_order_item_id")]
    public int NopOrderItemId { get; set; }

    /// <summary>
    /// Gets or sets the line status ("applied", "already_applied" or "failed")
    /// </summary>
    [JsonProperty("status")]
    public string Status { get; set; }

    /// <summary>
    /// Gets or sets the error message when <see cref="Status"/> is "failed"
    /// </summary>
    [JsonProperty("error")]
    public string Error { get; set; }
}
