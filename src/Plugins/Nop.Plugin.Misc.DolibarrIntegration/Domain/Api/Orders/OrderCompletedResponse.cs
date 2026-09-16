using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;

/// <summary>
/// Represents a response body from POST /api/index.php/nopcommerce/order_completed
/// </summary>
public class OrderCompletedResponse
{
    /// <summary>
    /// Gets or sets a value indicating whether this order was already recorded by a previous call
    /// (idempotent replay, keyed on order id); when true, no stock was moved by this call
    /// </summary>
    [JsonProperty("already_completed")]
    public bool AlreadyCompleted { get; set; }

    /// <summary>
    /// Gets or sets the per-item results
    /// </summary>
    [JsonProperty("items")]
    public IList<OrderCompletedResponseItem> Items { get; set; } = new List<OrderCompletedResponseItem>();
}
