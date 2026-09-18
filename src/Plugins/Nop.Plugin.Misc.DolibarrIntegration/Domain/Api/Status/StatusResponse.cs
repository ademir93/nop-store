using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Status;

/// <summary>
/// Represents a response body from GET /api/index.php/nopcommerce/status
/// </summary>
public class StatusResponse
{
    /// <summary>
    /// Gets or sets the status
    /// </summary>
    [JsonProperty("status")]
    public string Status { get; set; }

    /// <summary>
    /// Gets or sets the Dolibarr version
    /// </summary>
    [JsonProperty("dolibarr_version")]
    public string DolibarrVersion { get; set; }

    /// <summary>
    /// Gets or sets the Dolibarr module version
    /// </summary>
    [JsonProperty("module_version")]
    public string ModuleVersion { get; set; }

    /// <summary>
    /// Gets or sets the Dolibarr server time at response time
    /// </summary>
    [JsonProperty("server_time")]
    public DateTime ServerTime { get; set; }

    /// <summary>
    /// Gets or sets the id of the webshop warehouse on Dolibarr side
    /// </summary>
    [JsonProperty("webshop_warehouse_id")]
    public int WebshopWarehouseId { get; set; }

    /// <summary>
    /// Gets or sets the number of pending transfers
    /// </summary>
    [JsonProperty("pending_transfers")]
    public int PendingTransfers { get; set; }
}
