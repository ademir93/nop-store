using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Sales;

/// <summary>
/// Represents a response body from POST /api/index.php/nopcommerce/sales
/// </summary>
public class SalesSyncResponse
{
    /// <summary>
    /// Gets or sets the watermark to advance to, only when every line succeeded or was already applied
    /// </summary>
    [JsonProperty("high_watermark")]
    public int HighWatermark { get; set; }

    /// <summary>
    /// Gets or sets the per-line results
    /// </summary>
    [JsonProperty("lines")]
    public IList<SalesSyncResponseLine> Lines { get; set; } = new List<SalesSyncResponseLine>();
}
