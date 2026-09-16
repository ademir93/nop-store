using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;

/// <summary>
/// Represents a single sold product line reported to the order completed endpoint
/// </summary>
public class OrderCompletedRequestItem
{
    /// <summary>
    /// Gets or sets the nopCommerce product id, resolved on the Dolibarr side through the
    /// nopcommerce_external_id product extrafield
    /// </summary>
    [JsonProperty("productid")]
    public int ProductId { get; set; }

    /// <summary>
    /// Gets or sets the configured size attribute name (e.g. Veličina), omitted when the line has no attributes
    /// </summary>
    [JsonProperty("attribute", NullValueHandling = NullValueHandling.Ignore)]
    public string Attribute { get; set; }

    /// <summary>
    /// Gets or sets the sold value of <see cref="Attribute"/>, omitted when the line has no attributes
    /// </summary>
    [JsonProperty("attributeValue", NullValueHandling = NullValueHandling.Ignore)]
    public string AttributeValue { get; set; }

    /// <summary>
    /// Gets or sets the sold quantity
    /// </summary>
    [JsonProperty("quantity")]
    public int Quantity { get; set; }
}
