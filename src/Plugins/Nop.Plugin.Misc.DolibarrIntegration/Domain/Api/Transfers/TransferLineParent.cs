using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;

/// <summary>
/// Represents the parent product of a variant transfer line
/// </summary>
public class TransferLineParent
{
    /// <summary>
    /// Gets or sets the parent Dolibarr product id
    /// </summary>
    [JsonProperty("product_id")]
    public int ProductId { get; set; }

    /// <summary>
    /// Gets or sets the parent product reference
    /// </summary>
    [JsonProperty("ref")]
    public string Ref { get; set; }

    /// <summary>
    /// Gets or sets the parent product label
    /// </summary>
    [JsonProperty("label")]
    public string Label { get; set; }
}
