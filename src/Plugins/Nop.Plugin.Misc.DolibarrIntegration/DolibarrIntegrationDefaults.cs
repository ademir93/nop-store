namespace Nop.Plugin.Misc.DolibarrIntegration;

/// <summary>
/// Represents plugin constants
/// </summary>
public class DolibarrIntegrationDefaults
{
    /// <summary>
    /// Gets a plugin system name
    /// </summary>
    public static string SystemName => "Misc.DolibarrIntegration";

    /// <summary>
    /// Gets a name, type and period (in seconds) of the product synchronization task
    /// </summary>
    public static (string Name, string Type, int Period) SyncProductsTask =>
        ("sync_products", "Nop.Plugin.Misc.DolibarrIntegration.Services.SyncProductsTask", 300);
}
