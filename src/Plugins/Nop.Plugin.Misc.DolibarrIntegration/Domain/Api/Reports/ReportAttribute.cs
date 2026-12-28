using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;

/// <summary>
/// Represents an attribute value chosen from a list, such as a size
/// </summary>
public class ReportAttribute
{
    /// <summary>
    /// Gets or sets the attribute name
    /// </summary>
    [JsonProperty("name")]
    public string Name { get; set; }

    /// <summary>
    /// Gets or sets the chosen value
    /// </summary>
    [JsonProperty("value")]
    public string Value { get; set; }
}
