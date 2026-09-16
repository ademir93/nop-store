using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;

/// <summary>
/// Represents a per-item result reported back for a sold line
/// </summary>
public class OrderCompletedResponseItem
{
    /// <summary>
    /// Gets or sets the Dolibarr product id the line was resolved to
    /// </summary>
    [JsonProperty("fk_product")]
    public int FkProduct { get; set; }

    /// <summary>
    /// Gets or sets the id of the stock movement this line produced on the Dolibarr side
    /// </summary>
    [JsonProperty("stock_movement_id")]
    public int StockMovementId { get; set; }

    /// <summary>
    /// Gets or sets the remaining stock of this variant in the webshop warehouse, after the movement
    /// </summary>
    [JsonProperty("stock_reel")]
    public decimal StockReel { get; set; }
}
