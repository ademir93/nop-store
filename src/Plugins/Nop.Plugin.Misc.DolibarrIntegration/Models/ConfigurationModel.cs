using System.ComponentModel.DataAnnotations;
using Nop.Web.Framework.Models;
using Nop.Web.Framework.Mvc;
using Nop.Web.Framework.Mvc.ModelBinding;

namespace Nop.Plugin.Misc.DolibarrIntegration.Models;

/// <summary>
/// Represents a configuration model
/// </summary>
public record ConfigurationModel : BaseNopModel
{
    [NopResourceDisplayName("Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url")]
    public string Url { get; set; }

    [NopResourceDisplayName("Plugins.Misc.DolibarrIntegration.Configuration.Fields.Token")]
    [NoTrim]
    [DataType(DataType.Password)]
    public string Token { get; set; }
}
