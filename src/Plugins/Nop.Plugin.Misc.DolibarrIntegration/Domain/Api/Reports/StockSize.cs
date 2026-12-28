using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents the stock of one size of a product
/// </summary>
public class StockSize
{
    /// <summary>
    /// Gets or sets the attribute combination id
    /// </summary>
    [JsonProperty("combination_id")]
    public int CombinationId { get; set; }

    /// <summary>
    /// Gets or sets the SKU
    /// </summary>
    [JsonProperty("sku")]
    public string Sku { get; set; }

    /// <summary>
    /// Gets or sets the size and other values
    /// </summary>
    [JsonProperty("attributes")]
    public IList<ReportAttribute> Attributes { get; set; } = new List<ReportAttribute>();

    /// <summary>
    /// Gets or sets the stock
    /// </summary>
    [JsonProperty("quantity")]
    public int Quantity { get; set; }
}
