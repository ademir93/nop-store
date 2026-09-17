namespace Nop.Plugin.Misc.DolibarrIntegration.Domain;

/// <summary>
/// Represents the kind of stock movement a pending Dolibarr push reports
/// </summary>
public enum PendingPushMovementType
{
    /// <summary>
    /// A sold line from a paid order
    /// </summary>
    Sale = 10,

    /// <summary>
    /// A compensating movement reversing a previously completed order, in whole or in part: a
    /// cancellation, a full refund, or an accepted return. Carries <see cref="PendingPush.ReversalId"/>
    /// </summary>
    Reversal = 20
}
