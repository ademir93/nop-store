namespace Nop.Plugin.Misc.DolibarrIntegration.Domain;

/// <summary>
/// Represents the state of a pending Dolibarr push
/// </summary>
public enum PendingPushState
{
    /// <summary>
    /// Not yet sent, or a previous attempt failed; the next drain will retry it
    /// </summary>
    Pending = 10,

    /// <summary>
    /// Confirmed by Dolibarr, either applied or reported as already applied; the drain will not touch it again
    /// </summary>
    Sent = 20,

    /// <summary>
    /// Every attempt up to the configured ceiling failed; parked for visibility and no longer retried
    /// automatically, but can still be requeued deliberately
    /// </summary>
    Failed = 30
}
