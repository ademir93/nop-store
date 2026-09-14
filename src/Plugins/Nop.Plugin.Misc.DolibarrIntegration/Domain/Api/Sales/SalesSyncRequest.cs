using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Sales;

/// <summary>
/// Represents a request body for POST /api/index.php/nopcommerce/sales
/// </summary>
public class SalesSyncRequest
{
    /// <summary>
    /// Gets or sets the sold order item lines
    /// </summary>
    [JsonProperty("lines")]
    public IList<SalesSyncRequestLine> Lines { get; set; } = new List<SalesSyncRequestLine>();
}
