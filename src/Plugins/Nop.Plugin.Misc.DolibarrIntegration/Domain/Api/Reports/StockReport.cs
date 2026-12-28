using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents a page of product stock
/// </summary>
public class StockReport
{
    /// <summary>
    /// Gets or sets the number of products
    /// </summary>
    [JsonProperty("total")]
    public int Total { get; set; }

    /// <summary>
    /// Gets or sets the page, from 1
    /// </summary>
    [JsonProperty("page")]
    public int Page { get; set; }

    /// <summary>
    /// Gets or sets the number of products per page
    /// </summary>
    [JsonProperty("limit")]
    public int Limit { get; set; }

    /// <summary>
    /// Gets or sets the products
    /// </summary>
    [JsonProperty("products")]
    public IList<StockRow> Rows { get; set; } = new List<StockRow>();
}
