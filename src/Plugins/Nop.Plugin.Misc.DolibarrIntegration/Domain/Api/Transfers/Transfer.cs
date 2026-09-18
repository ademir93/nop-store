using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;

/// <summary>
/// Represents a pending stock transfer pushed in from Dolibarr
/// </summary>
public class Transfer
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
    /// Gets or sets the transfer label
    /// </summary>
    [JsonProperty("label")]
    public string Label { get; set; }

    /// <summary>
    /// Gets or sets the transfer status
    /// </summary>
    [JsonProperty("status")]
    public int Status { get; set; }

    /// <summary>
    /// Gets or sets the transfer origin
    /// </summary>
    [JsonProperty("origin")]
    public string Origin { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether stock was already moved on Dolibarr side
    /// </summary>
    [JsonProperty("stock_already_moved")]
    public bool StockAlreadyMoved { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this transfer was already synced
    /// </summary>
    [JsonProperty("sync_flag")]
    public bool SyncFlag { get; set; }

    /// <summary>
    /// Gets or sets the number of sync attempts made for this transfer
    /// </summary>
    [JsonProperty("sync_attempts")]
    public int SyncAttempts { get; set; }

    /// <summary>
    /// Gets or sets the token to use when acknowledging this transfer
    /// </summary>
    [JsonProperty("pull_token")]
    public string PullToken { get; set; }

    /// <summary>
    /// Gets or sets the source warehouse
    /// </summary>
    [JsonProperty("source_warehouse")]
    public Warehouse SourceWarehouse { get; set; }

    /// <summary>
    /// Gets or sets the webshop warehouse
    /// </summary>
    [JsonProperty("webshop_warehouse")]
    public Warehouse WebshopWarehouse { get; set; }

    /// <summary>
    /// Gets or sets the transfer creation date
    /// </summary>
    [JsonProperty("date_creation")]
    public DateTime DateCreation { get; set; }

    /// <summary>
    /// Gets or sets the transfer lines
    /// </summary>
    [JsonProperty("lines")]
    public IList<TransferLine> Lines { get; set; } = new List<TransferLine>();
}
