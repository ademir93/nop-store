using Nop.Core;
using Nop.Services.Common;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Plugins;
using Nop.Services.ScheduleTasks;

namespace Nop.Plugin.Misc.DolibarrIntegration;

/// <summary>
/// Represents Dolibarr integration plugin
/// </summary>
public class DolibarrIntegrationPlugin : BasePlugin, IMiscPlugin
{
    #region Fields

    private readonly ILocalizationService _localizationService;
    private readonly IScheduleTaskService _scheduleTaskService;
    private readonly ISettingService _settingService;
    private readonly IWebHelper _webHelper;

    #endregion

    #region Ctor

    public DolibarrIntegrationPlugin(ILocalizationService localizationService,
        IScheduleTaskService scheduleTaskService,
        ISettingService settingService,
        IWebHelper webHelper)
    {
        _localizationService = localizationService;
        _scheduleTaskService = scheduleTaskService;
        _settingService = settingService;
        _webHelper = webHelper;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Gets a configuration page URL
    /// </summary>
    public override string GetConfigurationPageUrl()
    {
        return $"{_webHelper.GetStoreLocation()}Admin/DolibarrIntegration/Configure";
    }

    /// <summary>
    /// Install the plugin
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public override async Task InstallAsync()
    {
        await _settingService.SaveSettingAsync(new DolibarrIntegrationSettings
        {
            Enabled = true,
            SizeAttributeName = DolibarrIntegrationDefaults.DefaultSizeAttributeName,
            DrainBatchSize = DolibarrIntegrationDefaults.DefaultDrainBatchSize,
            MaxAttempts = DolibarrIntegrationDefaults.DefaultMaxAttempts,
            RetryBackoffBaseSeconds = DolibarrIntegrationDefaults.DefaultRetryBackoffBaseSeconds,
            RetryBackoffMaxSeconds = DolibarrIntegrationDefaults.DefaultRetryBackoffMaxSeconds
        });

        if (await _scheduleTaskService.GetTaskByTypeAsync(DolibarrIntegrationDefaults.SyncProductsTask.Type) is null)
        {
            //the inbound pull flow (Dolibarr -> nopCommerce) is deferred and not wired up yet, see SyncProductsTask;
            //register the task disabled, following the precedent of Nop.Plugin.Misc.Zettle for a sync
            //task that must not run before it is ready
            await _scheduleTaskService.InsertTaskAsync(new()
            {
                Enabled = false,
                StopOnError = false,
                LastEnabledUtc = DateTime.UtcNow,
                Name = DolibarrIntegrationDefaults.SyncProductsTask.Name,
                Type = DolibarrIntegrationDefaults.SyncProductsTask.Type,
                Seconds = DolibarrIntegrationDefaults.SyncProductsTask.Period
            });
        }

        if (await _scheduleTaskService.GetTaskByTypeAsync(DolibarrIntegrationDefaults.DrainPendingPushesTask.Type) is null)
        {
            await _scheduleTaskService.InsertTaskAsync(new()
            {
                Enabled = true,
                StopOnError = false,
                LastEnabledUtc = DateTime.UtcNow,
                Name = DolibarrIntegrationDefaults.DrainPendingPushesTask.Name,
                Type = DolibarrIntegrationDefaults.DrainPendingPushesTask.Type,
                Seconds = DolibarrIntegrationDefaults.DrainPendingPushesTask.Period
            });
        }

        await _localizationService.AddOrUpdateLocaleResourceAsync(new Dictionary<string, string>
        {
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Enabled"] = "Enabled",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Enabled.Hint"] = "Enable or disable sending paid orders to Dolibarr. While disabled, no data is sent and no configuration error can affect checkout.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url"] = "URL",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url.Hint"] = "Enter the base URL of your Dolibarr instance API endpoint.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url.NotAbsolute"] = "The URL must be a complete, absolute address, e.g. https://your-dolibarr-instance.example.com/",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url.InvalidScheme"] = "The URL must start with http:// or https://",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Token"] = "API token",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Token.Hint"] = "Enter the API token used to authenticate with the Dolibarr API.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.WarehouseId"] = "Warehouse",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.WarehouseId.Hint"] = "Select the nopCommerce warehouse to synchronize stock with Dolibarr.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.SizeAttributeName"] = "Size attribute name",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.SizeAttributeName.Hint"] = "Enter the name of the product attribute that represents size. Only this attribute is sent to Dolibarr when an order is paid.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.SizeAttributeName.Required"] = "The size attribute name cannot be empty while the integration is enabled: every paid order with product attributes would fail to send.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Title"] = "Requeue a failed order",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.OrderId"] = "Order ID",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Hint"] = "A push is parked as failed once it exhausts its retry attempts and is no longer retried automatically. Enter the order ID here to reset its failed rows to pending; the next scheduled drain will retry them.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Button"] = "Requeue",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Success"] = "{0} row(s) of order {1} were reset to pending and will be retried on the next drain.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.NothingToRequeue"] = "Order {0} has no rows parked as failed.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.Title"] = "Status",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.LastSuccessfulPush"] = "Last successful push",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.LastSuccessfulPush.Never"] = "Never",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.PendingCount"] = "Pending",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.FailedCount"] = "Failed",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.Title"] = "Recent failures",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.Empty"] = "No pushes are currently parked as failed.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.OrderId"] = "Order",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.ProductId"] = "Product",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.AttemptCount"] = "Attempts",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.LastAttemptOn"] = "Last attempt",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.LastError"] = "Reason",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.Retry"] = "Retry",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.Button"] = "Test connection",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.InvalidUrl"] = "Enter a valid URL (starting with http:// or https://) before testing the connection.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.Success"] = "Connected. Dolibarr {0}, module {1}.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.Timeout"] = "The request timed out. Dolibarr did not respond in time - check the network path.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.ConnectionFailure"] = "Could not reach the host. Check the URL and the network path.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.AuthenticationRejected"] = "The API token was rejected.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.EndpointNotFound"] = "The endpoint was not found. The Dolibarr module may be missing or disabled.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.RequestFailed"] = "The request failed."
        });

        await base.InstallAsync();
    }

    /// <summary>
    /// Uninstall the plugin
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public override async Task UninstallAsync()
    {
        await _settingService.DeleteSettingAsync<DolibarrIntegrationSettings>();

        var scheduleTask = await _scheduleTaskService.GetTaskByTypeAsync(DolibarrIntegrationDefaults.SyncProductsTask.Type);
        if (scheduleTask is not null)
            await _scheduleTaskService.DeleteTaskAsync(scheduleTask);

        var drainTask = await _scheduleTaskService.GetTaskByTypeAsync(DolibarrIntegrationDefaults.DrainPendingPushesTask.Type);
        if (drainTask is not null)
            await _scheduleTaskService.DeleteTaskAsync(drainTask);

        await _localizationService.DeleteLocaleResourcesAsync("Plugins.Misc.DolibarrIntegration");

        await base.UninstallAsync();
    }

    #endregion
}
