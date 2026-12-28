using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Nop.Core;
using Nop.Plugin.Misc.DolibarrIntegration.Exceptions;
using Nop.Plugin.Misc.DolibarrIntegration.Models;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using Nop.Services.Configuration;
using Nop.Services.Helpers;
using Nop.Services.Localization;
using Nop.Services.Logging;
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

    private readonly IDateTimeHelper _dateTimeHelper;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILocalizationService _localizationService;
    private readonly ILogger _logger;
    private readonly INotificationService _notificationService;
    private readonly PendingPushService _pendingPushService;
    private readonly ISettingService _settingService;
    private readonly IStoreContext _storeContext;
    private readonly IWarehouseService _warehouseService;

    //number of recent failures shown on the configuration screen - enough to see a pattern without
    //turning the screen into a full log viewer
    private const int RecentFailuresLimit = 20;

    #endregion

    #region Ctor

    public DolibarrIntegrationController(IDateTimeHelper dateTimeHelper,
        IHttpClientFactory httpClientFactory,
        ILocalizationService localizationService,
        ILogger logger,
        INotificationService notificationService,
        PendingPushService pendingPushService,
        ISettingService settingService,
        IStoreContext storeContext,
        IWarehouseService warehouseService)
    {
        _dateTimeHelper = dateTimeHelper;
        _httpClientFactory = httpClientFactory;
        _localizationService = localizationService;
        _logger = logger;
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

    /// <summary>
    /// Convert a UTC date and time to the admin's local time, formatted for display; null through unchanged
    /// </summary>
    /// <param name="utc">The date and time (UTC), or null</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the formatted value, or null</returns>
    protected async Task<string> FormatUserTimeOrNullAsync(DateTime? utc)
    {
        if (!utc.HasValue)
            return null;

        return (await _dateTimeHelper.ConvertToUserTimeAsync(utc.Value, DateTimeKind.Utc)).ToString("G");
    }

    /// <summary>
    /// Populate the last successful push, the pending/failed counts and the most recent failures
    /// </summary>
    /// <param name="model">Configuration model</param>
    protected async Task PrepareStatusAsync(ConfigurationModel model)
    {
        model.LastSuccessfulPushOn = await FormatUserTimeOrNullAsync(await _pendingPushService.GetLastSuccessfulPushOnUtcAsync());

        model.PendingCount = await _pendingPushService.GetPendingCountAsync();
        model.FailedCount = await _pendingPushService.GetFailedCountAsync();

        var recentFailures = await _pendingPushService.GetRecentFailuresAsync(RecentFailuresLimit);
        foreach (var pendingPush in recentFailures)
        {
            model.RecentFailures.Add(new PendingPushFailureModel
            {
                OrderId = pendingPush.OrderId,
                ProductId = pendingPush.ProductId,
                AttemptCount = pendingPush.AttemptCount,
                LastAttemptOn = await FormatUserTimeOrNullAsync(pendingPush.LastAttemptOnUtc),
                LastError = pendingPush.LastError
            });
        }
    }

    /// <summary>
    /// Get the localized message describing a failed connection test, distinguishing an unreachable host,
    /// a rejected API key and a missing Dolibarr module endpoint from any other failure
    /// </summary>
    /// <param name="reason">The reason the test call failed</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the message</returns>
    protected async Task<string> GetTestConnectionFailureMessageAsync(DolibarrApiFailureReason reason)
    {
        var resourceKey = reason switch
        {
            DolibarrApiFailureReason.Timeout => "Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.Timeout",
            DolibarrApiFailureReason.ConnectionFailure => "Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.ConnectionFailure",
            DolibarrApiFailureReason.AuthenticationRejected => "Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.AuthenticationRejected",
            DolibarrApiFailureReason.EndpointNotFound => "Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.EndpointNotFound",
            _ => "Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.RequestFailed"
        };

        return await _localizationService.GetResourceAsync(resourceKey);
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
            SizeAttributeName = dolibarrIntegrationSettings.SizeAttributeName,
            ReportsKey = dolibarrIntegrationSettings.ReportsKey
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
        await PrepareStatusAsync(model);

        return View("~/Plugins/Misc.DolibarrIntegration/Views/Configure.cshtml", model);
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PLUGINS)]
    public async Task<IActionResult> Configure(ConfigurationModel model)
    {
        if (!ModelState.IsValid)
        {
            await _logger.WarningAsync(
                $"Dolibarr settings not saved: validation failed ({ModelState.ErrorCount} error(s): " +
                $"{string.Join("; ", ModelState.Where(entry => entry.Value.Errors.Count > 0).Select(entry => entry.Key))})");

            return await Configure();
        }

        var storeId = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var dolibarrIntegrationSettings = await _settingService.LoadSettingAsync<DolibarrIntegrationSettings>(storeId);

        dolibarrIntegrationSettings.Enabled = model.Enabled;
        dolibarrIntegrationSettings.Url = model.Url;
        dolibarrIntegrationSettings.Token = model.Token;
        dolibarrIntegrationSettings.WarehouseId = model.WarehouseId;
        dolibarrIntegrationSettings.SizeAttributeName = model.SizeAttributeName;
        dolibarrIntegrationSettings.ReportsKey = model.ReportsKey?.Trim();

        await _settingService.SaveSettingOverridablePerStoreAsync(dolibarrIntegrationSettings, settings => settings.Enabled, model.Enabled_OverrideForStore, storeId, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(dolibarrIntegrationSettings, settings => settings.Url, model.Url_OverrideForStore, storeId, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(dolibarrIntegrationSettings, settings => settings.Token, model.Token_OverrideForStore, storeId, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(dolibarrIntegrationSettings, settings => settings.WarehouseId, model.WarehouseId_OverrideForStore, storeId, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(dolibarrIntegrationSettings, settings => settings.SizeAttributeName, model.SizeAttributeName_OverrideForStore, storeId, false);
        //one key for the whole shop: the reports cover every store
        await _settingService.SaveSettingAsync(dolibarrIntegrationSettings, settings => settings.ReportsKey, 0, false);

        await _settingService.ClearCacheAsync();

        //the token is only reported as set or not, never its value
        await _logger.InformationAsync(
            $"Dolibarr settings saved: storeId={storeId}, enabled={model.Enabled}, target={DolibarrHttpClient.DescribeBaseUrl(model.Url)}, " +
            $"tokenSet={!string.IsNullOrEmpty(model.Token)}, warehouseId={model.WarehouseId}, sizeAttributeName={model.SizeAttributeName}, " +
            $"reportsKeySet={!string.IsNullOrEmpty(model.ReportsKey)}");

        _notificationService.SuccessNotification(await _localizationService.GetResourceAsync("Admin.Plugins.Saved"));

        return await Configure();
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PLUGINS)]
    public async Task<IActionResult> RequeueFailedPushes(int orderId)
    {
        await _logger.InformationAsync($"Dolibarr requeue of failed rows requested from the admin for order {orderId}");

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

    /// <summary>
    /// Test whether the given URL and token can reach a working Dolibarr connector, without saving the
    /// settings or sending any sale
    /// </summary>
    /// <param name="url">The URL to test</param>
    /// <param name="token">The API token to test</param>
    [HttpPost]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PLUGINS)]
    public async Task<IActionResult> TestConnection(string url, string token)
    {
        if (!DolibarrHttpClient.IsValidBaseUrl(url, out _))
        {
            await _logger.WarningAsync("Dolibarr test connection not started: the URL is not a valid http(s) base URL");

            return Json(new
            {
                success = false,
                message = await _localizationService.GetResourceAsync("Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.InvalidUrl")
            });
        }

        //a settings instance built only from the posted (possibly unsaved) URL and token - the DI-resolved
        //DolibarrHttpClient is bound to the saved settings, which is not necessarily what is being tested.
        //The named client still shares the typed client's proxy configuration (see NopStartup), so the
        //test exercises the same network path a real push would take
        var testSettings = new DolibarrIntegrationSettings { Enabled = true, Url = url, Token = token };

        try
        {
            await _logger.InformationAsync($"Dolibarr test connection started: target={DolibarrHttpClient.DescribeBaseUrl(url)}");

            var dolibarrHttpClient = new DolibarrHttpClient(
                _httpClientFactory.CreateClient(DolibarrIntegrationDefaults.TestConnectionHttpClientName), testSettings, _logger);
            var status = await dolibarrHttpClient.GetStatusAsync();

            await _logger.InformationAsync(
                $"Dolibarr test connection succeeded: target={DolibarrHttpClient.DescribeBaseUrl(url)}, " +
                $"dolibarrVersion={status?.DolibarrVersion}, moduleVersion={status?.ModuleVersion}");

            return Json(new
            {
                success = true,
                //values come from the remote server's response and are rendered as plain text client-side
                //(never through innerHTML) - see Configure.cshtml
                message = string.Format(
                    await _localizationService.GetResourceAsync("Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.Success"),
                    status?.DolibarrVersion, status?.ModuleVersion)
            });
        }
        catch (DolibarrApiException exception)
        {
            //the transport already logged the failure with its endpoint and status
            await _logger.WarningAsync(
                $"Dolibarr test connection failed: target={DolibarrHttpClient.DescribeBaseUrl(url)}, reason={exception.Reason}");

            return Json(new
            {
                success = false,
                message = await GetTestConnectionFailureMessageAsync(exception.Reason)
            });
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            //e.g. a token/URL value that is syntactically invalid as an HTTP header or URI - this must
            //still report failure as JSON rather than crash the action with an unhandled 500
            await _logger.ErrorAsync("Dolibarr test connection failed with an unexpected error", exception);

            return Json(new
            {
                success = false,
                message = await GetTestConnectionFailureMessageAsync(DolibarrApiFailureReason.RequestFailed)
            });
        }
    }

    #endregion
}
