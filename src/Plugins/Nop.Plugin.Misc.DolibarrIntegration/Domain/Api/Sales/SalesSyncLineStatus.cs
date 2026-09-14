namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Sales;

/// <summary>
/// Represents known values of <see cref="SalesSyncResponseLine.Status"/>
/// </summary>
public static class SalesSyncLineStatus
{
    /// <summary>
    /// Line was applied on Dolibarr side
    /// </summary>
    public const string Applied = "applied";

    /// <summary>
    /// Line was already applied on a previous run (idempotent replay)
    /// </summary>
    public const string AlreadyApplied = "already_applied";

    /// <summary>
    /// Line failed to apply
    /// </summary>
    public const string Failed = "failed";
}
