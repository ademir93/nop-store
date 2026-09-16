namespace Nop.Plugin.Misc.DolibarrIntegration.Domain;

/// <summary>
/// Represents the kind of stock movement a pending Dolibarr push reports
/// </summary>
public enum PendingPushMovementType
{
    /// <summary>
    /// A sold line from a paid order
    /// </summary>
    Sale = 10
}
