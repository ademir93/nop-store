using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents the stock of a product
/// </summary>
public class StockRow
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
    /// Gets or sets a value indicating whether customers can see the product
    /// </summary>
    [JsonProperty("published")]
    public bool Published { get; set; }

    /// <summary>
    /// Gets or sets the stock, null when the shop does not track it
    /// </summary>
    [JsonProperty("quantity")]
    public int? Quantity { get; set; }

    /// <summary>
    /// Gets or sets the stock by size
    /// </summary>
    [JsonProperty("sizes")]
    public IList<StockSize> Sizes { get; set; } = new List<StockSize>();
}
