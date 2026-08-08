using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Plugin.Shipping.Dexpress.Models;
using Nop.Plugin.Shipping.Dexpress.Services;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.Security;
using Nop.Web.Framework;
using Nop.Web.Framework.Controllers;
using Nop.Web.Framework.Mvc.Filters;

namespace Nop.Plugin.Shipping.Dexpress.Controllers;

[AutoValidateAntiforgeryToken]
[AuthorizeAdmin] //confirms access to the admin panel
[Area(AreaNames.ADMIN)] //specifies the area containing a controller or action
public class DexpressController : BasePluginController
{
    private readonly ILocalizationService _localizationService;
    private readonly IDexpressService _dexpressService;
    private readonly IDexpressLabelService _labelService;
    private readonly IPermissionService _permissionService;
    private readonly ISettingService _settingService;
    private readonly INotificationService _notificationService;
    private readonly DexpressSettings _dexpressSettings;

    public DexpressController(
        ILocalizationService localizationService,
        IDexpressService dexpressService,
        IDexpressLabelService labelService,
        IPermissionService permissionService,
        ISettingService settingService,
        INotificationService notificationService,
        DexpressSettings dexpressSettings)
    {
        _localizationService = localizationService;
        _dexpressService = dexpressService;
        _labelService = labelService;
        _permissionService = permissionService;
        _settingService = settingService;
        _notificationService = notificationService;
        _dexpressSettings = dexpressSettings;
    }
    
    [HttpGet]
    [CheckPermission(StandardPermission.Configuration.MANAGE_SHIPPING_SETTINGS)]
    public async Task<IActionResult> Configure()
    {
        var model = new ConfigurationModel
        {
            CClientId = _dexpressSettings.CClientId,
            Username = _dexpressSettings.Username,
            Password = _dexpressSettings.Password,
            ApiUrl = _dexpressSettings.ApiUrl,
            Datetime = _dexpressSettings.Datetime,
            Prefix = _dexpressSettings.Prefix,
            RangeFrom = _dexpressSettings.RangeFrom,
            RangeTo = _dexpressSettings.RangeTo,
            SenderName = _dexpressSettings.SenderName,
            SenderAddress = _dexpressSettings.SenderAddress,
            SenderAddressNum = _dexpressSettings.SenderAddressNum,
            SenderTownId = _dexpressSettings.SenderTownId,
            SenderContactName = _dexpressSettings.SenderContactName,
            SenderContactPhone = _dexpressSettings.SenderContactPhone,
            DeliveryTypeId = _dexpressSettings.DeliveryTypeId,
            PaymentBy = _dexpressSettings.PaymentBy,
            PaymentType = _dexpressSettings.PaymentType,
            BuyOutAccount = _dexpressSettings.BuyOutAccount,
            ShippingPrice = _dexpressSettings.ShippingPrice,
            NotifyCustomerOnStatusChange = _dexpressSettings.NotifyCustomerOnStatusChange,
            CustomerNotifyStatusCodes = _dexpressSettings.CustomerNotifyStatusCodes
        };

        return View("~/Plugins/Shipping.Dexpress/Views/Configure.cshtml", model);
    }
    
    [HttpPost]
    [CheckPermission(StandardPermission.Configuration.MANAGE_SHIPPING_SETTINGS)]
    public async Task<IActionResult> Configure(ConfigurationModel model)
    {
        //if (!ModelState.IsValid)
        //    return await Configure();

        _dexpressSettings.CClientId = model.CClientId;
        _dexpressSettings.Username = model.Username;
        _dexpressSettings.Password = model.Password;
        _dexpressSettings.ApiUrl = model.ApiUrl;
        _dexpressSettings.Datetime = model.Datetime;
        _dexpressSettings.Prefix = model.Prefix;
        _dexpressSettings.RangeFrom = model.RangeFrom;
        _dexpressSettings.RangeTo = model.RangeTo;
        _dexpressSettings.SenderName = model.SenderName;
        _dexpressSettings.SenderAddress = model.SenderAddress;
        _dexpressSettings.SenderAddressNum = model.SenderAddressNum;
        _dexpressSettings.SenderTownId = model.SenderTownId;
        _dexpressSettings.SenderContactName = model.SenderContactName;
        _dexpressSettings.SenderContactPhone = model.SenderContactPhone;
        _dexpressSettings.DeliveryTypeId = model.DeliveryTypeId;
        _dexpressSettings.PaymentBy = model.PaymentBy;
        _dexpressSettings.PaymentType = model.PaymentType;
        _dexpressSettings.BuyOutAccount = model.BuyOutAccount;
        _dexpressSettings.ShippingPrice = model.ShippingPrice;
        _dexpressSettings.NotifyCustomerOnStatusChange = model.NotifyCustomerOnStatusChange;
        _dexpressSettings.CustomerNotifyStatusCodes = model.CustomerNotifyStatusCodes;


        await _settingService.SaveSettingAsync(_dexpressSettings);

        _notificationService.SuccessNotification(await _localizationService.GetResourceAsync("Admin.Plugins.Saved"));

        return await Configure();
    }

    /// <summary>
    /// Print-only: renders the D Express A6 address label (packaging slip) for the given shipment
    /// from the tracking number already stored on it. Does NOT call the D Express AddShipment API.
    /// </summary>
    [HttpGet]
    [CheckPermission(StandardPermission.Orders.SHIPMENTS_VIEW)]
    public async Task<IActionResult> PrintLabel(int shipmentId)
    {
        var bytes = await _labelService.GenerateLabelPdfAsync(shipmentId);
        if (bytes == null)
            return NotFound();

        return File(bytes, MimeTypes.ApplicationPdf, $"dexpress-label-{shipmentId}.pdf");
    }
}