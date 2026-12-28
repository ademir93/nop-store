using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents an order, without customer data
/// </summary>
public class OrderRow
{
    /// <summary>
    /// Gets or sets the order id
    /// </summary>
    [JsonProperty("order_id")]
    public int OrderId { get; set; }

    /// <summary>
    /// Gets or sets the order number shown to the customer
    /// </summary>
    [JsonProperty("order_number")]
    public string OrderNumber { get; set; }

    /// <summary>
    /// Gets or sets when the order was placed
    /// </summary>
    [JsonProperty("created")]
    public string Created { get; set; }

    /// <summary>
    /// Gets or sets when the order was paid, null when it was not
    /// </summary>
    [JsonProperty("paid")]
    public string Paid { get; set; }

    /// <summary>
    /// Gets or sets the order status
    /// </summary>
    [JsonProperty("order_status")]
    public string OrderStatus { get; set; }

    /// <summary>
    /// Gets or sets the payment status
    /// </summary>
    [JsonProperty("payment_status")]
    public string PaymentStatus { get; set; }

    /// <summary>
    /// Gets or sets the shipping status
    /// </summary>
    [JsonProperty("shipping_status")]
    public string ShippingStatus { get; set; }

    /// <summary>
    /// Gets or sets the system name of the payment method
    /// </summary>
    [JsonProperty("payment_method")]
    public string PaymentMethod { get; set; }

    /// <summary>
    /// Gets or sets the shipping method
    /// </summary>
    [JsonProperty("shipping_method")]
    public string ShippingMethod { get; set; }

    /// <summary>
    /// Gets or sets the shipping cost, with tax
    /// </summary>
    [JsonProperty("shipping")]
    public decimal Shipping { get; set; }

    /// <summary>
    /// Gets or sets the order total, with tax and shipping
    /// </summary>
    [JsonProperty("total")]
    public decimal TotalAmount { get; set; }

    /// <summary>
    /// Gets or sets the amount refunded
    /// </summary>
    [JsonProperty("refunded")]
    public decimal RefundedAmount { get; set; }

    /// <summary>
    /// Gets or sets the products
    /// </summary>
    [JsonProperty("items")]
    public IList<OrderRowItem> Items { get; set; } = new List<OrderRowItem>();
}
