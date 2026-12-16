using System.Security.Cryptography;
using Nop.Core.Domain.Cms;
using Nop.Plugin.Misc.Klaviyo.Components;
using Nop.Services.Cms;
using Nop.Services.Common;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Plugins;
using Nop.Web.Framework.Infrastructure;
using Nop.Web.Framework.Mvc.Routing;

namespace Nop.Plugin.Misc.Klaviyo;

/// <summary>
/// Represents the Klaviyo plugin
/// </summary>
public class KlaviyoPlugin : BasePlugin, IMiscPlugin, IWidgetPlugin
{
    #region Fields

    private readonly ILocalizationService _localizationService;
    private readonly INopUrlHelper _nopUrlHelper;
    private readonly ISettingService _settingService;
    private readonly WidgetSettings _widgetSettings;

    #endregion

    #region Ctor

    public KlaviyoPlugin(ILocalizationService localizationService,
        INopUrlHelper nopUrlHelper,
        ISettingService settingService,
        WidgetSettings widgetSettings)
    {
        _localizationService = localizationService;
        _nopUrlHelper = nopUrlHelper;
        _settingService = settingService;
        _widgetSettings = widgetSettings;
    }

    #endregion

    #region Methods

    public override string GetConfigurationPageUrl()
    {
        return _nopUrlHelper.RouteUrl(KlaviyoDefaults.ConfigurationRouteName);
    }

    public Task<IList<string>> GetWidgetZonesAsync()
    {
        return Task.FromResult<IList<string>>([PublicWidgetZones.HeadHtmlTag, PublicWidgetZones.ProductDetailsBottom]);
    }

    public Type GetWidgetViewComponent(string widgetZone)
    {
        return typeof(KlaviyoScriptViewComponent);
    }

    public override async Task InstallAsync()
    {
        await _settingService.SaveSettingAsync(new KlaviyoSettings
        {
            UseOnsiteScript = true,
            SendServerEvents = true,
            SyncProfiles = true,
            SyncNewsletter = true,
            ExcludedCompanies = "google",
            DefaultPhoneCountryCode = "381",
            CartLinkSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32))
        });

        if (!_widgetSettings.ActiveWidgetSystemNames.Contains(KlaviyoDefaults.SystemName))
        {
            _widgetSettings.ActiveWidgetSystemNames.Add(KlaviyoDefaults.SystemName);
            await _settingService.SaveSettingAsync(_widgetSettings);
        }

        await _localizationService.AddOrUpdateLocaleResourceAsync(new Dictionary<string, string>
        {
            ["Plugins.Misc.Klaviyo.Connection"] = "Connection and settings",
            ["Plugins.Misc.Klaviyo.NotConnected"] = "Not connected",
            ["Plugins.Misc.Klaviyo.ConnectionFailed"] = "Klaviyo rejected the private API key: {0}",
            ["Plugins.Misc.Klaviyo.Sync"] = "Customer sync",
            ["Plugins.Misc.Klaviyo.SyncCustomers"] = "Sync customers",
            ["Plugins.Misc.Klaviyo.SyncDone"] = "Sent {0} customer profiles and {1} newsletter subscribers to Klaviyo. Klaviyo processes them in the background.",
            ["Plugins.Misc.Klaviyo.SyncFailed"] = "Sync stopped after {0} profiles and {1} subscribers: {2}",
            ["Plugins.Misc.Klaviyo.Flows"] = "Setting up forms and flows in Klaviyo",
            ["Plugins.Misc.Klaviyo.Fields.PrivateApiKey"] = "Private API key",
            ["Plugins.Misc.Klaviyo.Fields.PrivateApiKey.Hint"] = "Private API key from Klaviyo (Settings > API keys). Leave empty to keep the saved key.",
            ["Plugins.Misc.Klaviyo.Fields.PublicApiKey"] = "Public API key (site ID)",
            ["Plugins.Misc.Klaviyo.Fields.PublicApiKey.Hint"] = "Read from your Klaviyo account when the private key is saved.",
            ["Plugins.Misc.Klaviyo.Fields.NewsletterListId"] = "Newsletter list",
            ["Plugins.Misc.Klaviyo.Fields.NewsletterListId.Hint"] = "Klaviyo list that store newsletter subscribers are added to. The list's opt-in setting decides whether Klaviyo sends a confirmation email.",
            ["Plugins.Misc.Klaviyo.Fields.NewsletterListId.None"] = "Not selected",
            ["Plugins.Misc.Klaviyo.Fields.UseOnsiteScript"] = "Load Klaviyo onsite script",
            ["Plugins.Misc.Klaviyo.Fields.UseOnsiteScript.Hint"] = "Adds klaviyo.js to every page: shows Klaviyo sign-up forms, tracks Active on Site and Viewed Product.",
            ["Plugins.Misc.Klaviyo.Fields.SendServerEvents"] = "Send cart and order events",
            ["Plugins.Misc.Klaviyo.Fields.SendServerEvents.Hint"] = "Sends Added to Cart, Started Checkout and order events from the server. Needed for abandoned cart flows.",
            ["Plugins.Misc.Klaviyo.Fields.SyncProfiles"] = "Sync customer profiles",
            ["Plugins.Misc.Klaviyo.Fields.SyncProfiles.Hint"] = "Creates or updates the Klaviyo profile when a customer registers or changes their details.",
            ["Plugins.Misc.Klaviyo.Fields.SyncNewsletter"] = "Sync newsletter subscriptions",
            ["Plugins.Misc.Klaviyo.Fields.SyncNewsletter.Hint"] = "Subscribes and unsubscribes emails in the selected Klaviyo list when they change in the store.",
            ["Plugins.Misc.Klaviyo.Fields.ExcludedCompanies"] = "Excluded companies",
            ["Plugins.Misc.Klaviyo.Fields.ExcludedCompanies.Hint"] = "Customers whose Company field matches one of these names (comma-separated, case-insensitive) are left out of Klaviyo entirely: no profile sync, no cart or order events, no newsletter subscription and no browser identification. The billing address company counts too.",
            ["Plugins.Misc.Klaviyo.Fields.DefaultPhoneCountryCode"] = "Default phone country code",
            ["Plugins.Misc.Klaviyo.Fields.DefaultPhoneCountryCode.Hint"] = "Calling code, digits only (381 for Serbia), used to convert local numbers like 064... to international format. Numbers that can't be converted are not sent.",
            ["Plugins.Misc.Klaviyo.Fields.LogRequests"] = "Log requests",
            ["Plugins.Misc.Klaviyo.Fields.LogRequests.Hint"] = "Writes every Klaviyo request and response to the system log. Contains customer data; turn it off after debugging."
        });

        await base.InstallAsync();
    }

    public override async Task UninstallAsync()
    {
        if (_widgetSettings.ActiveWidgetSystemNames.Contains(KlaviyoDefaults.SystemName))
        {
            _widgetSettings.ActiveWidgetSystemNames.Remove(KlaviyoDefaults.SystemName);
            await _settingService.SaveSettingAsync(_widgetSettings);
        }

        await _settingService.DeleteSettingAsync<KlaviyoSettings>();
        await _localizationService.DeleteLocaleResourcesAsync("Plugins.Misc.Klaviyo");

        await base.UninstallAsync();
    }

    #endregion

    #region Properties

    public bool HideInWidgetList => true;

    #endregion
}
