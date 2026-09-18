using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;

/// <summary>
/// Represents a response body from GET /api/index.php/nopcommerce/transfers/pending
/// </summary>
public class TransfersPendingResponse
{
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
    [JsonProperty("count")]
    public int Count { get; set; }

    /// <summary>
    /// Gets or sets the pending transfers
    /// </summary>
    [JsonProperty("transfers")]
    public IList<Transfer> Transfers { get; set; } = new List<Transfer>();
}
