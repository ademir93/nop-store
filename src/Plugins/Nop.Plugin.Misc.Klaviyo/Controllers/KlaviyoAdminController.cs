using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Nop.Plugin.Misc.Klaviyo.Models;
using Nop.Plugin.Misc.Klaviyo.Services;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.Security;
using Nop.Web.Framework;
using Nop.Web.Framework.Controllers;
using Nop.Web.Framework.Mvc.Filters;

namespace Nop.Plugin.Misc.Klaviyo.Controllers;

[Area(AreaNames.ADMIN)]
[AuthorizeAdmin]
[AutoValidateAntiforgeryToken]
public class KlaviyoAdminController : BasePluginController
{
    #region Fields

    private const string ViewPath = "~/Plugins/Misc.Klaviyo/Views/Configure.cshtml";

    private readonly ILocalizationService _localizationService;
    private readonly INotificationService _notificationService;
    private readonly ISettingService _settingService;
    private readonly KlaviyoHttpClient _httpClient;
    private readonly KlaviyoProfileService _profileService;
    private readonly KlaviyoSettings _settings;

    #endregion

    #region Ctor

    public KlaviyoAdminController(ILocalizationService localizationService,
        INotificationService notificationService,
        ISettingService settingService,
        KlaviyoHttpClient httpClient,
        KlaviyoProfileService profileService,
        KlaviyoSettings settings)
    {
        _localizationService = localizationService;
        _notificationService = notificationService;
        _settingService = settingService;
        _httpClient = httpClient;
        _profileService = profileService;
        _settings = settings;
    }

    #endregion

    #region Utilities

    private async Task<ConfigurationModel> PrepareModelAsync()
    {
        var model = new ConfigurationModel
        {
            PrivateApiKey = _settings.PrivateApiKey,
            PublicApiKey = _settings.PublicApiKey,
            NewsletterListId = _settings.NewsletterListId,
            UseOnsiteScript = _settings.UseOnsiteScript,
            SendServerEvents = _settings.SendServerEvents,
            SyncProfiles = _settings.SyncProfiles,
            SyncNewsletter = _settings.SyncNewsletter,
            ExcludedCompanies = _settings.ExcludedCompanies,
            DefaultPhoneCountryCode = _settings.DefaultPhoneCountryCode,
            LogRequests = _settings.LogRequests,
            IsConnected = !string.IsNullOrEmpty(_settings.PrivateApiKey) && !string.IsNullOrEmpty(_settings.PublicApiKey)
        };

        model.AvailableLists.Add(new SelectListItem(await _localizationService.GetResourceAsync("Plugins.Misc.Klaviyo.Fields.NewsletterListId.None"), string.Empty));

        if (model.IsConnected)
        {
            var (lists, error) = await _httpClient.GetListsAsync();
            if (error is not null)
                _notificationService.WarningNotification(error);

            foreach (var (id, name) in lists)
                model.AvailableLists.Add(new SelectListItem(name, id, id == model.NewsletterListId));
        }

        return model;
    }

    #endregion

    #region Methods

    [CheckPermission(StandardPermission.Configuration.MANAGE_PLUGINS)]
    public async Task<IActionResult> Configure()
    {
        return View(ViewPath, await PrepareModelAsync());
    }

    [HttpPost, ActionName("Configure")]
    [FormValueRequired("save")]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PLUGINS)]
    public async Task<IActionResult> Configure(ConfigurationModel model)
    {
        if (!ModelState.IsValid)
            return await Configure();

        //the password box is rendered empty; an empty post keeps the stored key
        var privateKey = string.IsNullOrWhiteSpace(model.PrivateApiKey) ? _settings.PrivateApiKey : model.PrivateApiKey.Trim();

        if (privateKey != _settings.PrivateApiKey || string.IsNullOrEmpty(_settings.PublicApiKey))
        {
            if (string.IsNullOrEmpty(privateKey))
            {
                _settings.PublicApiKey = null;
            }
            else
            {
                var (publicKey, error) = await _httpClient.GetPublicApiKeyAsync(privateKey);
                if (error is not null)
                {
                    _notificationService.ErrorNotification(string.Format(
                        await _localizationService.GetResourceAsync("Plugins.Misc.Klaviyo.ConnectionFailed"), error));

                    return await Configure();
                }

                _settings.PublicApiKey = publicKey;
            }

            _settings.PrivateApiKey = privateKey;
        }

        _settings.NewsletterListId = model.NewsletterListId;
        _settings.UseOnsiteScript = model.UseOnsiteScript;
        _settings.SendServerEvents = model.SendServerEvents;
        _settings.SyncProfiles = model.SyncProfiles;
        _settings.SyncNewsletter = model.SyncNewsletter;
        _settings.ExcludedCompanies = model.ExcludedCompanies?.Trim();
        _settings.DefaultPhoneCountryCode = new string((model.DefaultPhoneCountryCode ?? string.Empty).Where(char.IsDigit).ToArray());
        _settings.LogRequests = model.LogRequests;

        await _settingService.SaveSettingAsync(_settings);

        _notificationService.SuccessNotification(await _localizationService.GetResourceAsync("Admin.Plugins.Saved"));

        return await Configure();
    }

    [HttpPost, ActionName("Configure")]
    [FormValueRequired("sync")]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PLUGINS)]
    public async Task<IActionResult> Sync()
    {
        if (string.IsNullOrEmpty(_settings.PublicApiKey))
            return await Configure();

        var (profiles, subscribers, error) = await _profileService.SyncAllAsync();

        if (error is not null)
            _notificationService.ErrorNotification(string.Format(await _localizationService.GetResourceAsync("Plugins.Misc.Klaviyo.SyncFailed"), profiles, subscribers, error));
        else
            _notificationService.SuccessNotification(string.Format(await _localizationService.GetResourceAsync("Plugins.Misc.Klaviyo.SyncDone"), profiles, subscribers));

        return await Configure();
    }

    #endregion
}
