using Nop.Core;

namespace Nop.Plugin.Shipping.Dexpress;

public class DexpressDefaults
{
    public static string SystemName => "Shipping.Dexpress";
    
    public static string UserAgent => $"nopCommerce-{NopVersion.CURRENT_VERSION}";
    
    public static (string Name, string Type, int Period) SynchronizationTask =>
        ("Synchronization (Dexpress addresses)", "Nop.Plugin.Shipping.Dexpress.Services.DexpressSyncTask", 86400);

    /// <summary>
    /// Fallback package mass (in grams) used when a shipment weight cannot be computed.
    /// </summary>
    public const int DefaultMassGrams = 500;

    /// <summary>
    /// Default value for the AddShipment "ReturnDoc" flag (0 = no return document).
    /// </summary>
    public const int ReturnDoc = 0;
}