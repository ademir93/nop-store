using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents the sales of a day or a month
/// </summary>
public class PeriodSales
{
    /// <summary>
    /// Gets or sets the day (2026-12-28) or month (2026-12)
    /// </summary>
    [JsonProperty("period")]
    public string Period { get; set; }

    /// <summary>
    /// Gets or sets the figures
    /// </summary>
    [JsonProperty("figures")]
    public SalesFigures Figures { get; set; } = new();
}
