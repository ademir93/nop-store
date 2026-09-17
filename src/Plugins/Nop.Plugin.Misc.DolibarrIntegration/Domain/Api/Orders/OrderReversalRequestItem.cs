using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;

/// <summary>
/// Represents a single line to reverse, reported to the order reversal endpoint
/// </summary>
public class OrderReversalRequestItem
{
    /// <summary>
    /// Gets or sets the nopCommerce product id recorded at completion time (the same id originally
    /// sent to order_completed for this line) - matched against the row Dolibarr recorded then, not
    /// re-resolved through the product catalog
    /// </summary>
    [JsonProperty("productid")]
    public int ProductId { get; set; }

    /// <summary>
    /// Gets or sets the quantity to reverse
    /// </summary>
    [JsonProperty("quantity")]
    public int Quantity { get; set; }
}
