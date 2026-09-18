using Nop.Core;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain;

/// <summary>
/// Represents a sold (or otherwise moved) product line queued for delivery to Dolibarr. A row is written
/// when the triggering order event happens and is only removed from the drain's attention once Dolibarr
/// has confirmed it - a restart or an ERP outage never loses it
/// </summary>
public class PendingPush : BaseEntity
{
    /// <summary>
    /// Gets or sets the order item identifier this row was raised for
    /// </summary>
    public int OrderItemId { get; set; }

    /// <summary>
    /// Gets or sets the order identifier; the drain groups rows by this value, since Dolibarr's
    /// order_completed endpoint accepts one order and all its sold lines per call
    /// </summary>
    public int OrderId { get; set; }

    /// <summary>
    /// Gets or sets the movement type identifier
    /// </summary>
    public int MovementTypeId { get; set; }

    /// <summary>
    /// Gets or sets the sold quantity
    /// </summary>
    public int Quantity { get; set; }

    /// <summary>
    /// Gets or sets the nopCommerce product id, resolved on the Dolibarr side through the
    /// nopcommerce_external_id product extrafield
    /// </summary>
    public int ProductId { get; set; }

    /// <summary>
    /// Gets or sets the configured size attribute name (e.g. Veličina); null when the line has no attributes
    /// </summary>
    public string Attribute { get; set; }

    /// <summary>
    /// Gets or sets the sold value of <see cref="Attribute"/>; null when the line has no attributes
    /// </summary>
    public string AttributeValue { get; set; }

    /// <summary>
    /// Gets or sets the id of this cancellation/refund/return on the nopCommerce side; null for a
    /// <see cref="PendingPushMovementType.Sale"/> row. The drain groups reversal rows by (<see cref="OrderId"/>,
    /// <see cref="ReversalId"/>) into one <c>order_reversal</c> call, and sends it as-is as Dolibarr's
    /// idempotency key - replaying it reverses nothing twice, and a different value on the same order is
    /// a separate, additional reversal
    /// </summary>
    public string ReversalId { get; set; }

    /// <summary>
    /// Gets or sets the state identifier
    /// </summary>
    public int StateId { get; set; }

    /// <summary>
    /// Gets or sets the number of delivery attempts made so far
    /// </summary>
    public int AttemptCount { get; set; }

    /// <summary>
    /// Gets or sets the date and time (UTC) of the last delivery attempt; null before the first attempt
    /// </summary>
    public DateTime? LastAttemptOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the reason the last attempt failed; null when there has been no failure yet
    /// </summary>
    public string LastError { get; set; }

    /// <summary>
    /// Gets or sets the earliest date and time (UTC) the row is eligible for another attempt; null means
    /// eligible immediately (no attempt made yet, or the row was just requeued)
    /// </summary>
    public DateTime? NextAttemptOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the token a drain run stamps on a row to claim it before delivering it; null when the
    /// row is unclaimed. Set and cleared atomically so two overlapping drain runs can never claim the same row
    /// </summary>
    public Guid? ClaimToken { get; set; }

    /// <summary>
    /// Gets or sets the date and time (UTC) the row was claimed; null when the row is unclaimed. A claim
    /// older than <see cref="Nop.Plugin.Misc.DolibarrIntegration.DolibarrIntegrationDefaults.ClaimLeaseDuration"/> is treated as abandoned (the
    /// run that made it crashed, or failed to persist its outcome) and becomes claimable again, rather than
    /// leaving the row stuck forever
    /// </summary>
    public DateTime? ClaimedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time (UTC) the row was queued
    /// </summary>
    public DateTime CreatedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the movement type
    /// </summary>
    public PendingPushMovementType MovementType
    {
        get => (PendingPushMovementType)MovementTypeId;
        set => MovementTypeId = (int)value;
    }

    /// <summary>
    /// Gets or sets the state
    /// </summary>
    public PendingPushState State
    {
        get => (PendingPushState)StateId;
        set => StateId = (int)value;
    }
}
