using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;

/// <summary>
/// Represents a request body for POST /api/index.php/nopcommerce/order_completed
/// </summary>
public class OrderCompletedRequest
{
    /// <summary>
    /// Gets or sets the nopCommerce order id
    /// </summary>
    [JsonProperty("orderid")]
    public int OrderId { get; set; }

    /// <summary>
    /// Gets or sets the sold product lines
    /// </summary>
    [JsonProperty("items")]
    public IList<OrderCompletedRequestItem> Items { get; set; } = new List<OrderCompletedRequestItem>();
}
