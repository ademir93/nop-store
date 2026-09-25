using Nop.Core;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain;

/// <summary>
/// Represents a Dolibarr transfer line whose stock was already added to the webshop. The row is written in
/// the same transaction as the stock, so a line pulled again (because its acknowledgement never reached
/// Dolibarr) is recognised and its quantity is never added twice
/// </summary>
public class AppliedTransferLine : BaseEntity
{
    /// <summary>
    /// Gets or sets the Dolibarr transfer line id; unique
    /// </summary>
    public int DolibarrLineId { get; set; }

    /// <summary>
    /// Gets or sets the Dolibarr transfer id
    /// </summary>
    public int DolibarrTransferId { get; set; }

    /// <summary>
    /// Gets or sets the product the stock was added to
    /// </summary>
    public int ProductId { get; set; }

    /// <summary>
    /// Gets or sets the attribute combination the stock was added to; null for a product without attributes
    /// </summary>
    public int? CombinationId { get; set; }

    /// <summary>
    /// Gets or sets the added quantity
    /// </summary>
    public int Quantity { get; set; }

    /// <summary>
    /// Gets or sets the date and time the stock was added
    /// </summary>
    public DateTime AppliedOnUtc { get; set; }
}
