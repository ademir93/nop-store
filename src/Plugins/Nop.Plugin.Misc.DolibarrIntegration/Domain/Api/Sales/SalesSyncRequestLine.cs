using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Sales;

/// <summary>
/// Represents a single sold line reported to Dolibarr
/// </summary>
public class SalesSyncRequestLine
{
    /// <summary>
    /// Gets or sets nopCommerce's own order item id (idempotency key, reused as-is)
    /// </summary>
    [JsonProperty("nop_order_item_id")]
    public int NopOrderItemId { get; set; }

    /// <summary>
    /// Gets or sets the Dolibarr product id mapped to the sold nopCommerce product
    /// </summary>
    [JsonProperty("dolibarr_product_id")]
    public int DolibarrProductId { get; set; }

    /// <summary>
    /// Gets or sets the sold quantity
    /// </summary>
    [JsonProperty("qty")]
    public int Qty { get; set; }

    /// <summary>
    /// Gets or sets the sale timestamp, ISO 8601 with offset (e.g. 2026-09-13T10:04:00+00:00)
    /// </summary>
    [JsonProperty("sold_at")]
    public string SoldAt { get; set; }
}
