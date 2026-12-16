using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;
using Nop.Web.Framework.Models;
using Nop.Web.Framework.Mvc.ModelBinding;

namespace Nop.Plugin.Misc.Klaviyo.Models;

/// <summary>
/// Represents the plugin configuration model
/// </summary>
public record ConfigurationModel : BaseNopModel
{
    [NopResourceDisplayName("Plugins.Misc.Klaviyo.Fields.PrivateApiKey")]
    [DataType(DataType.Password)]
    public string PrivateApiKey { get; set; }

    [NopResourceDisplayName("Plugins.Misc.Klaviyo.Fields.PublicApiKey")]
    public string PublicApiKey { get; set; }

    [NopResourceDisplayName("Plugins.Misc.Klaviyo.Fields.NewsletterListId")]
    public string NewsletterListId { get; set; }

    public IList<SelectListItem> AvailableLists { get; set; } = new List<SelectListItem>();

    [NopResourceDisplayName("Plugins.Misc.Klaviyo.Fields.UseOnsiteScript")]
    public bool UseOnsiteScript { get; set; }

    [NopResourceDisplayName("Plugins.Misc.Klaviyo.Fields.SendServerEvents")]
    public bool SendServerEvents { get; set; }

    [NopResourceDisplayName("Plugins.Misc.Klaviyo.Fields.SyncProfiles")]
    public bool SyncProfiles { get; set; }

    [NopResourceDisplayName("Plugins.Misc.Klaviyo.Fields.SyncNewsletter")]
    public bool SyncNewsletter { get; set; }

    [NopResourceDisplayName("Plugins.Misc.Klaviyo.Fields.ExcludedCompanies")]
    public string ExcludedCompanies { get; set; }

    [NopResourceDisplayName("Plugins.Misc.Klaviyo.Fields.DefaultPhoneCountryCode")]
    public string DefaultPhoneCountryCode { get; set; }

    [NopResourceDisplayName("Plugins.Misc.Klaviyo.Fields.LogRequests")]
    public bool LogRequests { get; set; }

    public bool IsConnected { get; set; }
}
