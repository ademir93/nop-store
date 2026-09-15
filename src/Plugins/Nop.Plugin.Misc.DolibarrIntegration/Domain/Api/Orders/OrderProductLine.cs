using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;

/// <summary>
/// Represents a single sold product line reported to the order completed endpoint
/// </summary>
public class OrderProductLine
{
    /// <summary>
    /// Gets or sets the order id
    /// </summary>
    [JsonProperty("orderid")]
    public int OrderId { get; set; }

    /// <summary>
    /// Gets or sets the product id
    /// </summary>
    [JsonProperty("productid")]
    public int ProductId { get; set; }

    /// <summary>
    /// Gets or sets the attribute name (e.g. Size)
    /// </summary>
    [JsonProperty("attribute")]
    public string Attribute { get; set; }

    /// <summary>
    /// Gets or sets the selected attribute value (e.g. S)
    /// </summary>
    [JsonProperty("attributeValue")]
    public string AttributeValue { get; set; }

    /// <summary>
    /// Gets or sets the sold quantity
    /// </summary>
    [JsonProperty("quantity")]
    public int Quantity { get; set; }
}
