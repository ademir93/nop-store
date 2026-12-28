using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents added up sales. Amounts include tax
/// </summary>
public class SalesFigures
{
    /// <summary>
    /// Gets or sets the number of paid orders
    /// </summary>
    [JsonProperty("orders")]
    public int Orders { get; set; }

    /// <summary>
    /// Gets or sets the quantity sold
    /// </summary>
    [JsonProperty("quantity_sold")]
    public int QuantitySold { get; set; }

    /// <summary>
    /// Gets or sets the quantity that came back
    /// </summary>
    [JsonProperty("quantity_returned")]
    public int QuantityReturned { get; set; }

    /// <summary>
    /// Gets or sets the amount paid
    /// </summary>
    [JsonProperty("amount")]
    public decimal Amount { get; set; }

    /// <summary>
    /// Gets or sets the amount returned or refunded
    /// </summary>
    [JsonProperty("returned_amount")]
    public decimal ReturnedAmount { get; set; }

    /// <summary>
    /// Gets the quantity sold minus the quantity returned
    /// </summary>
    [JsonProperty("quantity")]
    public int Quantity => QuantitySold - QuantityReturned;

    /// <summary>
    /// Gets the amount minus the returned amount
    /// </summary>
    [JsonProperty("net_amount")]
    public decimal NetAmount => Amount - ReturnedAmount;

    /// <summary>
    /// Add other figures to these
    /// </summary>
    /// <param name="other">Figures to add</param>
    public void Add(SalesFigures other)
    {
        Orders += other.Orders;
        QuantitySold += other.QuantitySold;
        QuantityReturned += other.QuantityReturned;
        Amount += other.Amount;
        ReturnedAmount += other.ReturnedAmount;
    }
}
