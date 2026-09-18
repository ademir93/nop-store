using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;

/// <summary>
/// Represents a response body from POST /api/index.php/nopcommerce/transfers/{id}/ack
/// </summary>
public class TransferAckResponse
{
    /// <summary>
    /// Gets or sets the Dolibarr transfer id
    /// </summary>
    [JsonProperty("transfer_id")]
    public int TransferId { get; set; }

    /// <summary>
    /// Gets or sets the transfer reference
    /// </summary>
    [JsonProperty("ref")]
    public string Ref { get; set; }

    /// <summary>
    /// Gets or sets the resulting transfer status
    /// </summary>
    [JsonProperty("status")]
    public int Status { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the transfer sync flag was set
    /// </summary>
    [JsonProperty("sync_flag")]
    public bool SyncFlag { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the transfer was already confirmed before this request
    /// </summary>
    [JsonProperty("already_synced")]
    public bool AlreadySynced { get; set; }

    /// <summary>
    /// Gets or sets the result message
    /// </summary>
    [JsonProperty("message")]
    public string Message { get; set; }
}
