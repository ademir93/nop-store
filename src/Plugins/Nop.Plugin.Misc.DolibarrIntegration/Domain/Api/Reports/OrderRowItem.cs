using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents a product in an order
/// </summary>
public class OrderRowItem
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
    /// Gets or sets the chosen size and other values
    /// </summary>
    [JsonProperty("attributes")]
    public IList<ReportAttribute> Attributes { get; set; } = new List<ReportAttribute>();

    /// <summary>
    /// Gets or sets the quantity ordered
    /// </summary>
    [JsonProperty("quantity")]
    public int Quantity { get; set; }

    /// <summary>
    /// Gets or sets the quantity that came back
    /// </summary>
    [JsonProperty("returned_quantity")]
    public int ReturnedQuantity { get; set; }

    /// <summary>
    /// Gets or sets the line amount, with tax
    /// </summary>
    [JsonProperty("amount")]
    public decimal Amount { get; set; }
}
