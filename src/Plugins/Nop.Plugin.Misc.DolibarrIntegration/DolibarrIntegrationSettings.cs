using Nop.Core.Configuration;

namespace Nop.Plugin.Misc.DolibarrIntegration;

/// <summary>
/// Represents plugin settings
/// </summary>
public class DolibarrIntegrationSettings : ISettings
{
    /// <summary>
    /// Gets or sets the Dolibarr API URL
    /// </summary>
    public string Url { get; set; }

    /// <summary>
    /// Gets or sets the Dolibarr API token
    /// </summary>
    public string Token { get; set; }

    /// <summary>
    /// Gets or sets the id of the nopCommerce warehouse used for stock synchronization
    /// </summary>
    public int WarehouseId { get; set; }
}
