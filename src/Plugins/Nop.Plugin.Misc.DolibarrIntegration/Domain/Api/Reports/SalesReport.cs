using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents the sales of a period
/// </summary>
public class SalesReport
{
    /// <summary>
    /// Gets or sets the currency of the amounts
    /// </summary>
    [JsonProperty("currency")]
    public string Currency { get; set; }

    /// <summary>
    /// Gets or sets the time zone of the days
    /// </summary>
    [JsonProperty("time_zone")]
    public string TimeZone { get; set; }

    /// <summary>
    /// Gets or sets the first day
    /// </summary>
    [JsonProperty("from")]
    public string From { get; set; }

    /// <summary>
    /// Gets or sets the last day, included
    /// </summary>
    [JsonProperty("to")]
    public string To { get; set; }

    /// <summary>
    /// Gets or sets the figures of the whole period
    /// </summary>
    [JsonProperty("totals")]
    public SalesFigures Totals { get; set; } = new();

    /// <summary>
    /// Gets or sets the rows by day or month
    /// </summary>
    [JsonProperty("periods")]
    public IList<PeriodSales> Periods { get; set; } = new List<PeriodSales>();

    /// <summary>
    /// Gets or sets the rows by product
    /// </summary>
    [JsonProperty("products")]
    public IList<ProductSales> Products { get; set; } = new List<ProductSales>();
}
