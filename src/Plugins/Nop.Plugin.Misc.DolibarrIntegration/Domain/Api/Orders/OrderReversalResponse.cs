using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;

/// <summary>
/// Represents a response body from POST /api/index.php/nopcommerce/order_reversal
/// </summary>
public class OrderReversalResponse
{
    /// <summary>
    /// Gets or sets a value indicating whether this reversal was already recorded by a previous call
    /// (idempotent replay, keyed on reversal id); when true, no stock was moved by this call
    /// </summary>
    [JsonProperty("already_reversed")]
    public bool AlreadyReversed { get; set; }

    /// <summary>
    /// Gets or sets the per-item results
    /// </summary>
    [JsonProperty("items")]
    public IList<OrderReversalResponseItem> Items { get; set; } = new List<OrderReversalResponseItem>();
}
