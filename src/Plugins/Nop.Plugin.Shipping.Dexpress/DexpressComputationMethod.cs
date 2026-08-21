using Nop.Core;
using Nop.Core.Domain.Cms;
using Nop.Core.Domain.Messages;
using Nop.Plugin.Shipping.Dexpress.Components;
using Nop.Plugin.Shipping.Dexpress.Services;
using Nop.Services.Cms;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Messages;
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
    private readonly IMessageTemplateService _messageTemplateService;
    private readonly IEmailAccountService _emailAccountService;
    private readonly EmailAccountSettings _emailAccountSettings;
    private readonly ILanguageService _languageService;
    private readonly DexpressSettings _dexpressSettings;

    public DexpressComputationMethod(
        ILocalizationService localizationService,
        IDexpressService dexpressService,
        IScheduleTaskService scheduleTaskService,
        ISettingService settingService,
        IWebHelper webHelper,
        WidgetSettings widgetSettings,
        IMessageTemplateService messageTemplateService,
        IEmailAccountService emailAccountService,
        EmailAccountSettings emailAccountSettings,
        ILanguageService languageService,
        DexpressSettings dexpressSettings)
    {
        _localizationService = localizationService;
        _dexpressService = dexpressService;
        _scheduleTaskService = scheduleTaskService;
        _settingService = settingService;
        _webHelper = webHelper;
        _widgetSettings = widgetSettings;
        _messageTemplateService = messageTemplateService;
        _emailAccountService = emailAccountService;
        _emailAccountSettings = emailAccountSettings;
        _languageService = languageService;
        _dexpressSettings = dexpressSettings;
    }

    /// <summary>
    /// Seeds everything the customer status-notification feature needs: the per-code status labels,
    /// the config-UI captions and the message template itself. Called from BOTH install and update so
    /// stores that already had the plugin pick the data up on a version bump. Every step is idempotent.
    /// </summary>
    protected virtual async Task AddStatusNotificationDataAsync()
    {
        //status labels - the English names apply to all languages...
        var englishStatuses = DexpressStatusCodes.EnglishNames
            .ToDictionary(status => DexpressStatusCodes.GetLocaleKey(status.Key), status => status.Value);
        await _localizationService.AddOrUpdateLocaleResourceAsync(englishStatuses);

        //...and are then overridden per Serbian language, since the shop's customers read Serbian
        var serbianStatuses = DexpressStatusCodes.SerbianNames
            .ToDictionary(status => DexpressStatusCodes.GetLocaleKey(status.Key), status => status.Value);

        foreach (var language in await _languageService.GetAllLanguagesAsync(showHidden: true))
        {
            if (language.LanguageCulture?.StartsWith("sr", StringComparison.InvariantCultureIgnoreCase) ?? false)
                await _localizationService.AddOrUpdateLocaleResourceAsync(serbianStatuses, language.Id);
        }

        //config UI captions + the admin message-template grid description
        await _localizationService.AddOrUpdateLocaleResourceAsync(new Dictionary<string, string>
        {
            ["Plugins.Shipping.Dex.Fields.NotifyCustomerOnStatusChange"] = "Notify customer on status change",
            ["Plugins.Shipping.Dex.Fields.NotifyCustomerOnStatusChange.Hint"] = "Check to email the customer whenever D Express reports a new shipment status.",
            ["Plugins.Shipping.Dex.Fields.CustomerNotifyStatusCodes"] = "Notifiable status codes",
            ["Plugins.Shipping.Dex.Fields.CustomerNotifyStatusCodes.Hint"] = "Comma-separated list of D Express status codes that trigger a customer email. Leave blank to use the default set.",
            [$"Admin.ContentManagement.MessageTemplates.Description.{DexpressDefaults.SHIPMENT_STATUS_CHANGED_CUSTOMER_NOTIFICATION}"] = "This message template is used to notify a customer that the D Express shipment status has changed",
        });

        //message template - only inserted when absent so an owner's edits are never overwritten
        var existingTemplates = await _messageTemplateService.GetMessageTemplatesByNameAsync(DexpressDefaults.SHIPMENT_STATUS_CHANGED_CUSTOMER_NOTIFICATION);
        if (existingTemplates?.Any() ?? false)
            return;

        var eaGeneral = await _emailAccountService.GetEmailAccountByIdAsync(_emailAccountSettings.DefaultEmailAccountId)
            ?? (await _emailAccountService.GetAllEmailAccountsAsync()).FirstOrDefault()
            ?? throw new Exception("Default email account cannot be loaded");

        await _messageTemplateService.InsertMessageTemplateAsync(new MessageTemplate
        {
            Name = DexpressDefaults.SHIPMENT_STATUS_CHANGED_CUSTOMER_NOTIFICATION,
            //%Order.OrderNumber% resolves to the order's CustomOrderNumber - the number the customer sees
            Subject = "%Store.Name%. Shipment status update for order #%Order.OrderNumber%",
            Body = $"<p>{Environment.NewLine}<a href=\"%Store.URL%\">%Store.Name%</a>{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Hello %Order.CustomerFullName%!,{Environment.NewLine}<br />{Environment.NewLine}The delivery status of your order has changed.{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Order Number: %Order.OrderNumber%{Environment.NewLine}<br />{Environment.NewLine}Shipment Code: %Dexpress.ShipmentCode%{Environment.NewLine}<br />{Environment.NewLine}New Status: %Dexpress.StatusName% (%Dexpress.StatusCode%){Environment.NewLine}<br />{Environment.NewLine}Status Date: %Dexpress.EventDate%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Thank you,{Environment.NewLine}<br />{Environment.NewLine}%Store.Name%{Environment.NewLine}</p>{Environment.NewLine}",
            IsActive = true,
            EmailAccountId = eaGeneral.Id
        });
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
        return Task.FromResult<IList<string>>(new List<string>
        {
            AdminWidgetZones.OrderShipmentDetailsButtons,
            PublicWidgetZones.AddressBottom
        });
    }

    public Type GetWidgetViewComponent(string widgetZone)
    {
        //public address forms get the municipality/town/street cascade;
        //the admin shipment-details zone keeps the notify-events table
        if (widgetZone == PublicWidgetZones.AddressBottom)
            return typeof(DexpressAddressFieldsViewComponent);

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

        //settings defaults - the feature ships enabled with the curated code set so a fresh install
        //already behaves sensibly without a trip to the configuration page
        _dexpressSettings.NotifyCustomerOnStatusChange = true;
        _dexpressSettings.CustomerNotifyStatusCodes = DexpressDefaults.DEFAULT_CUSTOMER_NOTIFY_STATUS_CODES;
        await _settingService.SaveSettingAsync(_dexpressSettings);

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
            ["Plugins.Shipping.Dex.Address.Number"] = "Street No:",
            ["Plugins.Shipping.Dex.Address.PhoneNumberInvalid"] = "Neispravan format broja telefona. Primer: 381641234567.",
            ["Plugins.Shipping.Dexpress.PrintLabel"] = "Print packaging slip",
        });

        //status labels, config-UI captions and the customer notification message template
        await AddStatusNotificationDataAsync();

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
            //the Address1 row is repurposed by the address widget as the house-number field
            ["Plugins.Shipping.Dex.Address.Number"] = "Street No:",
            ["Plugins.Shipping.Dex.Address.PhoneNumberInvalid"] = "Neispravan format broja telefona. Primer: 381641234567.",
        });

        //dropped with the old forked address partial - it only survives on stores installed before the
        //widget rewrite, where it is an easy misedit for the near-identical Address.Number label
        await _localizationService.DeleteLocaleResourceAsync("Plugins.Shipping.Dex.Address.NumberofStreet");

        await AddStatusNotificationDataAsync();

        //InstallAsync seeds these settings, but a store that already had the plugin never ran it again -
        //it would upgrade with NotifyCustomerOnStatusChange == false and the feature dead despite the
        //template and resources being in place. A blank CSV is the reliable "never configured" signal,
        //because the settings row predates this feature and the config UI always writes a non-blank list.
        //Do NOT turn this into an unconditional overwrite: that would stomp a deliberate opt-out by an
        //owner who already disabled the notifications.
        if (string.IsNullOrWhiteSpace(_dexpressSettings.CustomerNotifyStatusCodes))
        {
            _dexpressSettings.NotifyCustomerOnStatusChange = true;
            _dexpressSettings.CustomerNotifyStatusCodes = DexpressDefaults.DEFAULT_CUSTOMER_NOTIFY_STATUS_CODES;
            await _settingService.SaveSettingAsync(_dexpressSettings);
        }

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

        //message template
        var messageTemplates = await _messageTemplateService.GetMessageTemplatesByNameAsync(DexpressDefaults.SHIPMENT_STATUS_CHANGED_CUSTOMER_NOTIFICATION);
        foreach (var messageTemplate in messageTemplates ?? new List<MessageTemplate>())
            await _messageTemplateService.DeleteMessageTemplateAsync(messageTemplate);

        //locales - the "Plugins.Shipping.Dex" prefix already covers both the field captions and the
        //status keys ("Plugins.Shipping.Dexpress.Status.*"), so only the admin grid description is extra
        await _localizationService.DeleteLocaleResourcesAsync("Plugins.Shipping.Dex");
        await _localizationService.DeleteLocaleResourceAsync($"Admin.ContentManagement.MessageTemplates.Description.{DexpressDefaults.SHIPMENT_STATUS_CHANGED_CUSTOMER_NOTIFICATION}");

        await base.UninstallAsync();
    }

}