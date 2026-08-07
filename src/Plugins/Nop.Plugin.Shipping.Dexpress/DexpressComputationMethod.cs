using Nop.Core;
using Nop.Core.Domain.Cms;
using Nop.Plugin.Shipping.Dexpress.Components;
using Nop.Plugin.Shipping.Dexpress.Services;
using Nop.Services.Cms;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Plugins;
using Nop.Services.ScheduleTasks;
using Nop.Services.Shipping;
using Nop.Services.Shipping.Tracking;
using Nop.Web.Framework.Infrastructure;

namespace Nop.Plugin.Shipping.Dexpress;

public class DexpressComputationMethod : BasePlugin, IShippingRateComputationMethod, IWidgetPlugin
{
    private readonly ILocalizationService _localizationService;
    private readonly IDexpressService _dexpressService;
    protected readonly IScheduleTaskService _scheduleTaskService;
    private readonly ISettingService _settingService;
    private readonly IWebHelper _webHelper;
    private readonly WidgetSettings _widgetSettings;

    public DexpressComputationMethod(
        ILocalizationService localizationService,
        IDexpressService dexpressService,
        IScheduleTaskService scheduleTaskService,
        ISettingService settingService,
        IWebHelper webHelper,
        WidgetSettings widgetSettings)
    {
        _localizationService = localizationService;
        _dexpressService = dexpressService;
        _scheduleTaskService = scheduleTaskService;
        _settingService = settingService;
        _webHelper = webHelper;
        _widgetSettings = widgetSettings;
    }

    /// <summary>
    /// Ensures this plugin is registered as an active widget so its widget zones actually render.
    /// Idempotent - safe to call from Install and Update.
    /// </summary>
    protected async Task EnsureWidgetActiveAsync()
    {
        if (_widgetSettings.ActiveWidgetSystemNames.Contains(PluginDescriptor.SystemName))
            return;

        _widgetSettings.ActiveWidgetSystemNames.Add(PluginDescriptor.SystemName);
        await _settingService.SaveSettingAsync(_widgetSettings);
    }

    #region IWidgetPlugin

    /// <summary>Show the widget in the admin widget list so it can also be toggled manually.</summary>
    public bool HideInWidgetList => false;

    public Task<IList<string>> GetWidgetZonesAsync()
    {
        return Task.FromResult<IList<string>>(new List<string> { AdminWidgetZones.OrderShipmentDetailsButtons });
    }

    public Type GetWidgetViewComponent(string widgetZone)
    {
        return typeof(DexpressNotifyEventsViewComponent);
    }

    #endregion
    
    public async Task<GetShippingOptionResponse> GetShippingOptionsAsync(GetShippingOptionRequest getShippingOptionRequest)
    {
        if (getShippingOptionRequest == null)
            throw new ArgumentNullException(nameof(getShippingOptionRequest));

        if (!getShippingOptionRequest.Items?.Any() ?? true)
            return new GetShippingOptionResponse { Errors = new[] { "No shipment items" } };

        if (getShippingOptionRequest.ShippingAddress?.CountryId == null)
            return new GetShippingOptionResponse { Errors = new[] { "Shipping address is not set" } };

        return await _dexpressService.GetRatesAsync(getShippingOptionRequest);
    }
    
    public Task<decimal?> GetFixedRateAsync(GetShippingOptionRequest getShippingOptionRequest)
    {
        return Task.FromResult<decimal?>(null);
    }
    
    public Task<IShipmentTracker> GetShipmentTrackerAsync()
    {
        return Task.FromResult<IShipmentTracker>(new DexpressShipmentTracker());
    }
    
    public override string GetConfigurationPageUrl()
    {
        return $"{_webHelper.GetStoreLocation()}Admin/Dexpress/Configure";
    }
    
    public override async Task InstallAsync()
    {
        if (await _scheduleTaskService.GetTaskByTypeAsync(DexpressDefaults.SynchronizationTask.Type) == null)
        {
            await _scheduleTaskService.InsertTaskAsync(new()
            {
                Enabled = true,
                StopOnError = true,
                Name = DexpressDefaults.SynchronizationTask.Name,
                Type = DexpressDefaults.SynchronizationTask.Type,
                Seconds = DexpressDefaults.SynchronizationTask.Period,
            });
        }
        
        //locales
        await _localizationService.AddOrUpdateLocaleResourceAsync(new Dictionary<string, string>
        {
            ["Plugins.Shipping.Dex.Fields.CClientId"] = "Client Id",
            ["Plugins.Shipping.Dex.Fields.CClientId.Hint"] = "Specify Dex client id.",
            ["Plugins.Shipping.Dex.Fields.Username"] = "Username",
            ["Plugins.Shipping.Dex.Fields.Username.Hint"] = "Specify Dex username.",
            ["Plugins.Shipping.Dex.Fields.Password"] = "Password",
            ["Plugins.Shipping.Dex.Fields.Password.Hint"] = "Specify Dex password.",
            ["Plugins.Shipping.Dex.Fields.ApiUrl"] = "Api Url",
            ["Plugins.Shipping.Dex.Fields.ApiUrl.Hint"] = "Api Url of Dex web service.",
            ["Plugins.Shipping.Dex.Fields.Datetime"] = "Datetime for request",
            ["Plugins.Shipping.Dex.Fields.Datetime.Hint"] = "Specify request datetime.",
            ["Plugins.Shipping.Dex.Fields.Prefix"] = "Prefix for street codes",
            ["Plugins.Shipping.Dex.Fields.Prefix.Hint"] = "Specify prefix for street codes.",
            ["Plugins.Shipping.Dex.Fields.RangeFrom"] = "Range From",
            ["Plugins.Shipping.Dex.Fields.RangeFrom.Hint"] = "Specify range from for street codes.",
            ["Plugins.Shipping.Dex.Fields.RangeTo"] = "Range To",
            ["Plugins.Shipping.Dex.Fields.RangeTo.Hint"] = "Specify range to for street codes.",
            ["Plugins.Shipping.Dex.Fields.SenderName"] = "Sender name",
            ["Plugins.Shipping.Dex.Fields.SenderName.Hint"] = "Specify the sender/client name (Pošiljalac / Nalogodavac).",
            ["Plugins.Shipping.Dex.Fields.SenderAddress"] = "Sender street",
            ["Plugins.Shipping.Dex.Fields.SenderAddress.Hint"] = "Specify the sender street name.",
            ["Plugins.Shipping.Dex.Fields.SenderAddressNum"] = "Sender street number",
            ["Plugins.Shipping.Dex.Fields.SenderAddressNum.Hint"] = "Specify the sender house/street number.",
            ["Plugins.Shipping.Dex.Fields.SenderTownId"] = "Sender town id",
            ["Plugins.Shipping.Dex.Fields.SenderTownId.Hint"] = "Specify the Dexpress external town id of the sender/pickup location.",
            ["Plugins.Shipping.Dex.Fields.SenderContactName"] = "Sender contact name",
            ["Plugins.Shipping.Dex.Fields.SenderContactName.Hint"] = "Specify the sender contact person name.",
            ["Plugins.Shipping.Dex.Fields.SenderContactPhone"] = "Sender contact phone",
            ["Plugins.Shipping.Dex.Fields.SenderContactPhone.Hint"] = "Specify the sender contact phone (format 381xxxxxxxxx).",
            ["Plugins.Shipping.Dex.Fields.DeliveryTypeId"] = "Delivery type id",
            ["Plugins.Shipping.Dex.Fields.DeliveryTypeId.Hint"] = "Specify the Dexpress delivery type id (DlTypeID). Default is 2.",
            ["Plugins.Shipping.Dex.Fields.PaymentBy"] = "Payment by",
            ["Plugins.Shipping.Dex.Fields.PaymentBy.Hint"] = "Specify who pays the postage (PaymentBy). Default is 0.",
            ["Plugins.Shipping.Dex.Fields.PaymentType"] = "Payment type",
            ["Plugins.Shipping.Dex.Fields.PaymentType.Hint"] = "Specify the postage payment type (PaymentType). Default is 2.",
            ["Plugins.Shipping.Dex.Fields.BuyOutAccount"] = "Buy-out account",
            ["Plugins.Shipping.Dex.Fields.BuyOutAccount.Hint"] = "Bank account for the cash-on-delivery payout (otkupnina).",
            ["Plugins.Shipping.Dex.Fields.ShippingPrice"] = "Shipping price",
            ["Plugins.Shipping.Dex.Fields.ShippingPrice.Hint"] = "The flat shipping rate charged to the customer.",
            ["Plugins.Shipping.Dex.Address.Municipality"] = "Grad",
            ["Plugins.Shipping.Dex.Address.Town"] = "Opština",
            ["Plugins.Shipping.Dex.Address.Street"] = "Ulica",
            ["Plugins.Shipping.Dex.Address.SelectMunicipality"] = "Odaberi grad",
            ["Plugins.Shipping.Dex.Address.SelectTown"] = "Odaberi opštinu",
            ["Plugins.Shipping.Dex.Address.SelectStreet"] = "Odaberi ulicu",
            ["Plugins.Shipping.Dex.Address.NumberofStreet"] = "Broj ulice",
            ["Plugins.Shipping.Dex.Address.Number"] = "Broj",
            ["Plugins.Shipping.Dex.Address.PhoneNumberInvalid"] = "Neispravan format broja telefona. Primer: 381641234567.",
            ["Plugins.Shipping.Dexpress.PrintLabel"] = "Print packaging slip",
        });

        //activate the widget so the shipment-details notify-events table renders
        await EnsureWidgetActiveAsync();

        await base.InstallAsync();
    }

    /// <summary>
    /// Runs on the plugin-update path (triggered by a plugin.json version bump). Used here to activate
    /// the widget on stores where the plugin was already installed before the widget was added.
    /// </summary>
    public override async Task UpdateAsync(string currentVersion, string targetVersion)
    {
        await EnsureWidgetActiveAsync();

        //register locale resources added after the initial install so existing stores pick them up
        await _localizationService.AddOrUpdateLocaleResourceAsync(new Dictionary<string, string>
        {
            ["Plugins.Shipping.Dex.Fields.ShippingPrice"] = "Shipping price",
            ["Plugins.Shipping.Dex.Fields.ShippingPrice.Hint"] = "The flat shipping rate charged to the customer.",
        });

        await base.UpdateAsync(currentVersion, targetVersion);
    }
    
    public override async Task UninstallAsync()
    {
        //schedule task
        var task = await _scheduleTaskService.GetTaskByTypeAsync(DexpressDefaults.SynchronizationTask.Type);
        if (task != null)
            await _scheduleTaskService.DeleteTaskAsync(task);

        //settings
        await _settingService.DeleteSettingAsync<DexpressSettings>();

        //deactivate the widget
        if (_widgetSettings.ActiveWidgetSystemNames.Contains(PluginDescriptor.SystemName))
        {
            _widgetSettings.ActiveWidgetSystemNames.Remove(PluginDescriptor.SystemName);
            await _settingService.SaveSettingAsync(_widgetSettings);
        }

        //locales
        await _localizationService.DeleteLocaleResourcesAsync("Plugins.Shipping.Dex");

        await base.UninstallAsync();
    }

}