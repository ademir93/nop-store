using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents the sales of a product
/// </summary>
public class ProductSales
{
    /// <summary>
    /// Gets or sets the product id
    /// </summary>
    [JsonProperty("product_id")]
    public int ProductId { get; set; }

    /// <summary>
    /// Gets or sets the product name
    /// </summary>
    [JsonProperty("name")]
    public string Name { get; set; }

    /// <summary>
    /// Gets or sets the SKU
    /// </summary>
    [JsonProperty("sku")]
    public string Sku { get; set; }

    /// <summary>
    /// Gets or sets the figures
    /// </summary>
    [JsonProperty("figures")]
    public SalesFigures Figures { get; set; } = new();

    /// <summary>
    /// Gets or sets the sales by size
    /// </summary>
    [JsonProperty("sizes")]
    public IList<SizeSales> Sizes { get; set; } = new List<SizeSales>();
}
