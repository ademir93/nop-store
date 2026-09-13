using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Misc.DolibarrIntegration.Models;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.Security;
using Nop.Web.Framework;
using Nop.Web.Framework.Controllers;
using Nop.Web.Framework.Mvc.Filters;

namespace Nop.Plugin.Misc.DolibarrIntegration.Controllers;

[AuthorizeAdmin]
[Area(AreaNames.ADMIN)]
[AutoValidateAntiforgeryToken]
public class DolibarrIntegrationController : BasePluginController
{
    #region Fields

    private readonly ILocalizationService _localizationService;
    private readonly INotificationService _notificationService;
    private readonly ISettingService _settingService;

    #endregion

    #region Ctor

    public DolibarrIntegrationController(ILocalizationService localizationService,
        INotificationService notificationService,
        ISettingService settingService)
    {
        _localizationService = localizationService;
        _notificationService = notificationService;
        _settingService = settingService;
    }

    #endregion

    #region Methods

    [CheckPermission(StandardPermission.Configuration.MANAGE_PLUGINS)]
    public async Task<IActionResult> Configure()
    {
        var dolibarrIntegrationSettings = await _settingService.LoadSettingAsync<DolibarrIntegrationSettings>();

        var model = new ConfigurationModel
        {
            Url = dolibarrIntegrationSettings.Url,
            Token = dolibarrIntegrationSettings.Token
        };

        return View("~/Plugins/Misc.DolibarrIntegration/Views/Configure.cshtml", model);
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PLUGINS)]
    public async Task<IActionResult> Configure(ConfigurationModel model)
    {
        if (!ModelState.IsValid)
            return await Configure();

        var dolibarrIntegrationSettings = await _settingService.LoadSettingAsync<DolibarrIntegrationSettings>();
        dolibarrIntegrationSettings.Url = model.Url;
        dolibarrIntegrationSettings.Token = model.Token;

        await _settingService.SaveSettingAsync(dolibarrIntegrationSettings);

        _notificationService.SuccessNotification(await _localizationService.GetResourceAsync("Admin.Plugins.Saved"));

        return await Configure();
    }

    #endregion
}
