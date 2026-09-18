using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;

/// <summary>
/// Represents a Dolibarr warehouse
/// </summary>
public class Warehouse
{
    /// <summary>
    /// Gets or sets the warehouse id
    /// </summary>
    [JsonProperty("id")]
    public int Id { get; set; }

    /// <summary>
    /// Gets or sets the warehouse reference
    /// </summary>
    [JsonProperty("ref")]
    public string Ref { get; set; }

    /// <summary>
    /// Gets or sets the warehouse label
    /// </summary>
    [JsonProperty("label")]
    public string Label { get; set; }
}
