namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents a way to group the sales report
/// </summary>
public enum SalesGroupBy
{
    /// <summary>
    /// One row for each day
    /// </summary>
    Day,

    /// <summary>
    /// One row for each month
    /// </summary>
    Month,

    /// <summary>
    /// One row for each product, with its sizes
    /// </summary>
    Product
}
