namespace Nop.Plugin.Shipping.Dexpress.Services;

/// <summary>
/// Builds the D Express "packaging slip" / address-label PDF for a locally created shipment.
/// This is a PRINT-ONLY operation: it renders the tracking number already stored on the shipment
/// and never calls the D Express AddShipment API (that stays event driven in <see cref="DexpressService"/>).
/// </summary>
public interface IDexpressLabelService
{
    /// <summary>
    /// Generates the A6 portrait shipping-label PDF for the given shipment.
    /// Never throws for missing/partial data - missing values are rendered as placeholders ("-").
    /// </summary>
    /// <param name="shipmentId">Local shipment id.</param>
    /// <returns>PDF file bytes, or null when the shipment does not exist.</returns>
    Task<byte[]> GenerateLabelPdfAsync(int shipmentId);
}
