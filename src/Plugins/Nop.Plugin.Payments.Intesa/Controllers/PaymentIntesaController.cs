using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Nop.Core;
using Nop.Plugin.Payments.Intesa.Models;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.Security;
using Nop.Web.Framework;
using Nop.Web.Framework.Controllers;
using Nop.Web.Framework.Mvc.Filters;

namespace Nop.Plugin.Payments.Intesa.Controllers;

/// <summary>
/// Represents the plugin admin configuration controller
/// </summary>
[AuthorizeAdmin]
[Area(AreaNames.ADMIN)]
[AutoValidateAntiforgeryToken]
public class PaymentIntesaController : BasePaymentController
{
    #region Fields

    protected readonly ILocalizationService _localizationService;
    protected readonly INotificationService _notificationService;
    protected readonly ISettingService _settingService;
    protected readonly IStoreContext _storeContext;

    #endregion

    #region Ctor

    public PaymentIntesaController(ILocalizationService localizationService,
        INotificationService notificationService,
        ISettingService settingService,
        IStoreContext storeContext)
    {
        _localizationService = localizationService;
        _notificationService = notificationService;
        _settingService = settingService;
        _storeContext = storeContext;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Fills the static dropdown value lists
    /// </summary>
    /// <param name="model">Configuration model</param>
    protected static void PrepareSelectLists(ConfigurationModel model)
    {
        model.TransactionTypeValues = new List<SelectListItem>
        {
            new() { Text = IntesaDefaults.TransactionTypes.Auth, Value = IntesaDefaults.TransactionTypes.Auth },
            new() { Text = IntesaDefaults.TransactionTypes.PreAuth, Value = IntesaDefaults.TransactionTypes.PreAuth }
        };

        model.HashAlgorithmValues = new List<SelectListItem>
        {
            new() { Text = IntesaDefaults.HashAlgorithms.Ver2, Value = IntesaDefaults.HashAlgorithms.Ver2 },
            new() { Text = IntesaDefaults.HashAlgorithms.Ver3, Value = IntesaDefaults.HashAlgorithms.Ver3 }
        };

        model.LanguageValues = new List<SelectListItem>
        {
            new() { Text = IntesaDefaults.Languages.Serbian, Value = IntesaDefaults.Languages.Serbian },
            new() { Text = IntesaDefaults.Languages.English, Value = IntesaDefaults.Languages.English }
        };
    }

    #endregion

    #region Methods

    [CheckPermission(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)]
    public async Task<IActionResult> Configure()
    {
        //load settings for a chosen store scope
        var storeScope = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var settings = await _settingService.LoadSettingAsync<IntesaPaymentSettings>(storeScope);

        var model = new ConfigurationModel
        {
            ClientId = settings.ClientId,
            StoreKey = settings.StoreKey,
            GatewayUrl = settings.GatewayUrl,
            TransactionType = settings.TransactionType,
            HashAlgorithm = settings.HashAlgorithm,
            Language = settings.Language,
            StoreType = settings.StoreType,
            CurrencyCode = settings.CurrencyCode,
            RefreshTime = settings.RefreshTime,
            Instalment = settings.Instalment,
            ShopUrl = settings.ShopUrl,
            PassBillingInfo = settings.PassBillingInfo,
            AdditionalFee = settings.AdditionalFee,
            AdditionalFeePercentage = settings.AdditionalFeePercentage,
            ActiveStoreScopeConfiguration = storeScope
        };
        PrepareSelectLists(model);

        if (storeScope > 0)
        {
            model.ClientId_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.ClientId, storeScope);
            model.StoreKey_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.StoreKey, storeScope);
            model.GatewayUrl_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.GatewayUrl, storeScope);
            model.TransactionType_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.TransactionType, storeScope);
            model.HashAlgorithm_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.HashAlgorithm, storeScope);
            model.Language_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.Language, storeScope);
            model.StoreType_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.StoreType, storeScope);
            model.CurrencyCode_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.CurrencyCode, storeScope);
            model.RefreshTime_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.RefreshTime, storeScope);
            model.Instalment_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.Instalment, storeScope);
            model.ShopUrl_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.ShopUrl, storeScope);
            model.PassBillingInfo_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.PassBillingInfo, storeScope);
            model.AdditionalFee_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.AdditionalFee, storeScope);
            model.AdditionalFeePercentage_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.AdditionalFeePercentage, storeScope);
        }

        return View("~/Plugins/Payments.Intesa/Views/Configure.cshtml", model);
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)]
    public async Task<IActionResult> Configure(ConfigurationModel model)
    {
        if (!ModelState.IsValid)
            return await Configure();

        //load settings for a chosen store scope
        var storeScope = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var settings = await _settingService.LoadSettingAsync<IntesaPaymentSettings>(storeScope);

        //save settings
        settings.ClientId = model.ClientId;
        settings.StoreKey = model.StoreKey;
        settings.GatewayUrl = model.GatewayUrl;
        settings.TransactionType = model.TransactionType;
        settings.HashAlgorithm = model.HashAlgorithm;
        settings.Language = model.Language;
        settings.StoreType = model.StoreType;
        settings.CurrencyCode = model.CurrencyCode;
        settings.RefreshTime = model.RefreshTime;
        settings.Instalment = model.Instalment;
        settings.ShopUrl = model.ShopUrl;
        settings.PassBillingInfo = model.PassBillingInfo;
        settings.AdditionalFee = model.AdditionalFee;
        settings.AdditionalFeePercentage = model.AdditionalFeePercentage;

        /* We do not clear cache after each setting update.
         * This behavior can increase performance because cached settings will not be cleared
         * and loaded from database after each update */
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.ClientId, model.ClientId_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.StoreKey, model.StoreKey_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.GatewayUrl, model.GatewayUrl_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.TransactionType, model.TransactionType_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.HashAlgorithm, model.HashAlgorithm_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.Language, model.Language_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.StoreType, model.StoreType_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.CurrencyCode, model.CurrencyCode_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.RefreshTime, model.RefreshTime_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.Instalment, model.Instalment_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.ShopUrl, model.ShopUrl_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.PassBillingInfo, model.PassBillingInfo_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.AdditionalFee, model.AdditionalFee_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.AdditionalFeePercentage, model.AdditionalFeePercentage_OverrideForStore, storeScope, false);

        //now clear settings cache
        await _settingService.ClearCacheAsync();

        _notificationService.SuccessNotification(await _localizationService.GetResourceAsync("Admin.Plugins.Saved"));

        return await Configure();
    }

    #endregion
}
