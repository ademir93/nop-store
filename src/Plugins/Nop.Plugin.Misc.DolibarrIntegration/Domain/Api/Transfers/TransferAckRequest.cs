using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;

/// <summary>
/// Represents a request body for POST /api/index.php/nopcommerce/transfers/{id}/ack
/// </summary>
public class TransferAckRequest
{
    /// <summary>
    /// Gets or sets the pull token received with the transfer
    /// </summary>
    [JsonProperty("pull_token")]
    public string PullToken { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the transfer was applied successfully on the nopCommerce side
    /// </summary>
    [JsonProperty("success")]
    public bool Success { get; set; }

    /// <summary>
    /// Gets or sets the error message, set when <see cref="Success"/> is false
    /// </summary>
    [JsonProperty("error", NullValueHandling = NullValueHandling.Ignore)]
    public string Error { get; set; }

    /// <summary>
    /// Gets or sets the acknowledged transfer lines
    /// </summary>
    [JsonProperty("lines")]
    public IList<TransferAckRequestLine> Lines { get; set; } = new List<TransferAckRequestLine>();
}
