using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents a page of orders, without customer data
/// </summary>
public class OrdersReport
{
    /// <summary>
    /// Gets or sets the currency of the amounts
    /// </summary>
    [JsonProperty("currency")]
    public string Currency { get; set; }

    /// <summary>
    /// Gets or sets the time zone of the dates
    /// </summary>
    [JsonProperty("time_zone")]
    public string TimeZone { get; set; }

    /// <summary>
    /// Gets or sets the number of orders found
    /// </summary>
    [JsonProperty("total")]
    public int Total { get; set; }

    /// <summary>
    /// Gets or sets the page, from 1
    /// </summary>
    [JsonProperty("page")]
    public int Page { get; set; }

    /// <summary>
    /// Gets or sets the number of orders per page
    /// </summary>
    [JsonProperty("limit")]
    public int Limit { get; set; }

    /// <summary>
    /// Gets or sets the orders, latest first
    /// </summary>
    [JsonProperty("orders")]
    public IList<OrderRow> Rows { get; set; } = new List<OrderRow>();
}
