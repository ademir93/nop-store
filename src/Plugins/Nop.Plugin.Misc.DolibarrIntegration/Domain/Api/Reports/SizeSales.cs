using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents the sales of one size of a product
/// </summary>
public class SizeSales
{
    /// <summary>
    /// Gets or sets the size and other values
    /// </summary>
    [JsonProperty("attributes")]
    public IList<ReportAttribute> Attributes { get; set; } = new List<ReportAttribute>();

    /// <summary>
    /// Gets or sets the quantity sold minus the quantity returned
    /// </summary>
    [JsonProperty("quantity")]
    public int Quantity { get; set; }

    /// <summary>
    /// Gets or sets the amount minus the returned amount
    /// </summary>
    [JsonProperty("net_amount")]
    public decimal NetAmount { get; set; }
}
