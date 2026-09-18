using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;

/// <summary>
/// Represents a variant attribute value on a transfer line
/// </summary>
public class TransferLineAttribute
{
    /// <summary>
    /// Gets or sets the attribute id
    /// </summary>
    [JsonProperty("attribute_id")]
    public int AttributeId { get; set; }

    /// <summary>
    /// Gets or sets the attribute reference
    /// </summary>
    [JsonProperty("attribute_ref")]
    public string AttributeRef { get; set; }

    /// <summary>
    /// Gets or sets the attribute label
    /// </summary>
    [JsonProperty("attribute_label")]
    public string AttributeLabel { get; set; }

    /// <summary>
    /// Gets or sets the attribute value id
    /// </summary>
    [JsonProperty("value_id")]
    public int ValueId { get; set; }

    /// <summary>
    /// Gets or sets the attribute value reference
    /// </summary>
    [JsonProperty("value_ref")]
    public string ValueRef { get; set; }

    /// <summary>
    /// Gets or sets the attribute value label
    /// </summary>
    [JsonProperty("value_label")]
    public string ValueLabel { get; set; }
}
