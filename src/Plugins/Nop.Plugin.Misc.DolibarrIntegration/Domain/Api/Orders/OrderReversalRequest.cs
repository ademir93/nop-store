using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;

/// <summary>
/// Represents a request body for POST /api/index.php/nopcommerce/order_reversal
/// </summary>
public class OrderReversalRequest
{
    /// <summary>
    /// Gets or sets the nopCommerce order id, previously recorded by order_completed
    /// </summary>
    [JsonProperty("orderid")]
    public int OrderId { get; set; }

    /// <summary>
    /// Gets or sets the id of this cancellation/refund/return on the nopCommerce side. Replaying the
    /// same value is what makes the call idempotent - a different value on the same order is a
    /// separate, additional reversal
    /// </summary>
    [JsonProperty("reversalid")]
    public string ReversalId { get; set; }

    /// <summary>
    /// Gets or sets the items and quantities to reverse
    /// </summary>
    [JsonProperty("items")]
    public IList<OrderReversalRequestItem> Items { get; set; } = new List<OrderReversalRequestItem>();
}
