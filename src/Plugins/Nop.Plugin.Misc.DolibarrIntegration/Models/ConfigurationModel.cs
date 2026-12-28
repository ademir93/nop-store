using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;
using Nop.Web.Framework.Models;
using Nop.Web.Framework.Mvc;
using Nop.Web.Framework.Mvc.ModelBinding;

namespace Nop.Plugin.Misc.DolibarrIntegration.Models;

/// <summary>
/// Represents a configuration model
/// </summary>
public record ConfigurationModel : BaseNopModel, ISettingsModel
{
    public int ActiveStoreScopeConfiguration { get; set; }

    [NopResourceDisplayName("Plugins.Misc.DolibarrIntegration.Configuration.Fields.Enabled")]
    public bool Enabled { get; set; }
    public bool Enabled_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url")]
    public string Url { get; set; }
    public bool Url_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Misc.DolibarrIntegration.Configuration.Fields.Token")]
    [NoTrim]
    [DataType(DataType.Password)]
    public string Token { get; set; }
    public bool Token_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Misc.DolibarrIntegration.Configuration.Fields.WarehouseId")]
    public int WarehouseId { get; set; }
    public bool WarehouseId_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Misc.DolibarrIntegration.Configuration.Fields.SizeAttributeName")]
    public string SizeAttributeName { get; set; }
    public bool SizeAttributeName_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Misc.DolibarrIntegration.Configuration.Fields.ReportsKey")]
    [DataType(DataType.Password)]
    public string ReportsKey { get; set; }

    public IList<SelectListItem> AvailableWarehouses { get; set; } = new List<SelectListItem>();

    public string LastSuccessfulPushOn { get; set; }

    public int PendingCount { get; set; }

    public int FailedCount { get; set; }

    public IList<PendingPushFailureModel> RecentFailures { get; set; } = new List<PendingPushFailureModel>();
}
