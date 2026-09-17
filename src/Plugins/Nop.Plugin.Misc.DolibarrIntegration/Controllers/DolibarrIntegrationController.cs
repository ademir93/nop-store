using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Nop.Core;
using Nop.Plugin.Misc.DolibarrIntegration.Models;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.Security;
using Nop.Services.Shipping;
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
    private readonly PendingPushService _pendingPushService;
    private readonly ISettingService _settingService;
    private readonly IStoreContext _storeContext;
    private readonly IWarehouseService _warehouseService;

    #endregion

    #region Ctor

    public DolibarrIntegrationController(ILocalizationService localizationService,
        INotificationService notificationService,
        PendingPushService pendingPushService,
        ISettingService settingService,
        IStoreContext storeContext,
        IWarehouseService warehouseService)
    {
        _localizationService = localizationService;
        _notificationService = notificationService;
        _pendingPushService = pendingPushService;
        _settingService = settingService;
        _storeContext = storeContext;
        _warehouseService = warehouseService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Populate the list of available nopCommerce warehouses
    /// </summary>
    /// <param name="model">Configuration model</param>
    protected async Task PrepareAvailableWarehousesAsync(ConfigurationModel model)
    {
        model.AvailableWarehouses.Add(new SelectListItem { Text = "---", Value = "0" });

        var warehouses = await _warehouseService.GetAllWarehousesAsync();
        foreach (var warehouse in warehouses)
        {
            model.AvailableWarehouses.Add(new SelectListItem
            {
                Text = warehouse.Name,
                Value = warehouse.Id.ToString(),
                Selected = warehouse.Id == model.WarehouseId
            });
        }
    }

    #endregion

    #region Methods

    [CheckPermission(StandardPermission.Configuration.MANAGE_PLUGINS)]
    public async Task<IActionResult> Configure()
    {
        var storeId = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var dolibarrIntegrationSettings = await _settingService.LoadSettingAsync<DolibarrIntegrationSettings>(storeId);

        var model = new ConfigurationModel
        {
            ActiveStoreScopeConfiguration = storeId,
            Enabled = dolibarrIntegrationSettings.Enabled,
            Url = dolibarrIntegrationSettings.Url,
            Token = dolibarrIntegrationSettings.Token,
            WarehouseId = dolibarrIntegrationSettings.WarehouseId,
            SizeAttributeName = dolibarrIntegrationSettings.SizeAttributeName
        };

        if (storeId > 0)
        {
            model.Enabled_OverrideForStore = await _settingService.SettingExistsAsync(dolibarrIntegrationSettings, settings => settings.Enabled, storeId);
            model.Url_OverrideForStore = await _settingService.SettingExistsAsync(dolibarrIntegrationSettings, settings => settings.Url, storeId);
            model.Token_OverrideForStore = await _settingService.SettingExistsAsync(dolibarrIntegrationSettings, settings => settings.Token, storeId);
            model.WarehouseId_OverrideForStore = await _settingService.SettingExistsAsync(dolibarrIntegrationSettings, settings => settings.WarehouseId, storeId);
            model.SizeAttributeName_OverrideForStore = await _settingService.SettingExistsAsync(dolibarrIntegrationSettings, settings => settings.SizeAttributeName, storeId);
        }

        await PrepareAvailableWarehousesAsync(model);

        return View("~/Plugins/Misc.DolibarrIntegration/Views/Configure.cshtml", model);
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PLUGINS)]
    public async Task<IActionResult> Configure(ConfigurationModel model)
    {
        if (!ModelState.IsValid)
            return await Configure();

        var storeId = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var dolibarrIntegrationSettings = await _settingService.LoadSettingAsync<DolibarrIntegrationSettings>(storeId);

        dolibarrIntegrationSettings.Enabled = model.Enabled;
        dolibarrIntegrationSettings.Url = model.Url;
        dolibarrIntegrationSettings.Token = model.Token;
        dolibarrIntegrationSettings.WarehouseId = model.WarehouseId;
        dolibarrIntegrationSettings.SizeAttributeName = model.SizeAttributeName;

        await _settingService.SaveSettingOverridablePerStoreAsync(dolibarrIntegrationSettings, settings => settings.Enabled, model.Enabled_OverrideForStore, storeId, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(dolibarrIntegrationSettings, settings => settings.Url, model.Url_OverrideForStore, storeId, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(dolibarrIntegrationSettings, settings => settings.Token, model.Token_OverrideForStore, storeId, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(dolibarrIntegrationSettings, settings => settings.WarehouseId, model.WarehouseId_OverrideForStore, storeId, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(dolibarrIntegrationSettings, settings => settings.SizeAttributeName, model.SizeAttributeName_OverrideForStore, storeId, false);

        await _settingService.ClearCacheAsync();

        _notificationService.SuccessNotification(await _localizationService.GetResourceAsync("Admin.Plugins.Saved"));

        return await Configure();
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PLUGINS)]
    public async Task<IActionResult> RequeueFailedPushes(int orderId)
    {
        var requeuedCount = await _pendingPushService.RequeueFailedPushesByOrderIdAsync(orderId);

        if (requeuedCount > 0)
        {
            _notificationService.SuccessNotification(string.Format(
                await _localizationService.GetResourceAsync("Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Success"),
                requeuedCount, orderId));
        }
        else
        {
            _notificationService.WarningNotification(string.Format(
                await _localizationService.GetResourceAsync("Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.NothingToRequeue"),
                orderId));
        }

        return await Configure();
    }

    #endregion
}
