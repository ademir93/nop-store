using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Core.Domain.Common;
using Nop.Plugin.Shipping.Dexpress.Domain;
using Nop.Plugin.Shipping.Dexpress.Models;
using Nop.Plugin.Shipping.Dexpress.Services;
using Nop.Services.Attributes;
using Nop.Services.Common;
using Nop.Services.Customers;
using Nop.Services.Directory;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Web.Controllers;
using Nop.Web.Factories;

namespace Nop.Plugin.Shipping.Dexpress.Controllers;

public class DexpressCustomerController : BasePublicController
{
    //required Serbian phone format: 381 + landline (381[1-9] + 7-8 digits) or mobile (38167 + 6-8 digits)
    private static readonly Regex _phoneRegex =
        new(@"^(381[1-9][0-9]{7,8}|38167[0-9]{6,8})$", RegexOptions.Compiled);

    protected readonly AddressSettings _addressSettings;
    protected readonly ICustomerService _customerService;
    protected readonly IWorkContext _workContext;
    protected readonly IAddressModelFactory _addressModelFactory;
    protected readonly ICountryService _countryService;
    protected readonly IAttributeParser<AddressAttribute, AddressAttributeValue> _addressAttributeParser;
    protected readonly IAddressService _addressService;
    protected readonly INotificationService _notificationService;
    protected readonly ILocalizationService _localizationService;
    protected readonly IDexpressService _dexpressService;
    protected readonly ICustomerModelFactory _customerModelFactory;

    public DexpressCustomerController(
        AddressSettings addressSettings,
        ICustomerService customerService,
        IWorkContext workContext,
        IAddressModelFactory addressModelFactory,
        ICountryService countryService,
        IAttributeParser<AddressAttribute, AddressAttributeValue> addressAttributeParser,
        IAddressService addressService,
        INotificationService notificationService,
        ILocalizationService localizationService,
        IDexpressService dexpressService,
        ICustomerModelFactory customerModelFactory)
    {
        _addressSettings = addressSettings;
        _customerService = customerService;
        _workContext = workContext;
        _addressModelFactory = addressModelFactory;
        _countryService = countryService;
        _addressAttributeParser = addressAttributeParser;
        _addressService = addressService;
        _notificationService = notificationService;
        _localizationService = localizationService;
        _dexpressService = dexpressService;
        _customerModelFactory = customerModelFactory;
    }
    
    public virtual async Task<IActionResult> AddressAdd()
    {
        if (!await _customerService.IsRegisteredAsync(await _workContext.GetCurrentCustomerAsync()))
            return Challenge();

        var model = new DexpressAddress();
        await _addressModelFactory.PrepareAddressModelAsync(model.Address,
            address: null,
            excludeProperties: false,
            addressSettings: _addressSettings);

        model.Address.CountryId = 198; //Serbia
        model.Address.StateProvinceId = 1433; //Serbia

        model.Address.Municipalities = await _dexpressService.GetAllMunicipalitiesAsync();
        
        return View("~/Plugins/Shipping.Dexpress/Views/Customer/AddressAdd.cshtml", model);
    }

    [HttpPost]
    public virtual async Task<IActionResult> AddressAdd(DexpressAddress model, IFormCollection form)
    {
        var customer = await _workContext.GetCurrentCustomerAsync();
        if (!await _customerService.IsRegisteredAsync(customer))
            return Challenge();

        //custom address attributes
        var customAttributes = await _addressAttributeParser.ParseCustomAttributesAsync(form, NopCommonDefaults.AddressAttributeControlName);
        var customAttributeWarnings = await _addressAttributeParser.GetAttributeWarningsAsync(customAttributes);
        foreach (var error in customAttributeWarnings)
        {
            ModelState.AddModelError("", error);
        }

        await ReconcileDexpressAddressValidationAsync(model.Address);

        if (ModelState.IsValid)
        {
            var address = model.Address.ToEntity();
            address.CustomAttributes = customAttributes;
            address.CreatedOnUtc = DateTime.UtcNow;
            //some validation
            if (address.CountryId == 0)
                address.CountryId = null;
            if (address.StateProvinceId == 0)
                address.StateProvinceId = null;

            await ApplyDexpressLocationAsync(address, model.Address);

            await _addressService.InsertAddressAsync(address);

            await _dexpressService.InsertDexAddressAsync(new DexAddress
            {
                AddressId = address.Id,
                MunicipalityId = model.Address.MunicipalityId,
                TownId = model.Address.TownId,
                StreetId = model.Address.StreetId,
            });

            await _customerService.InsertCustomerAddressAsync(customer, address);

            _notificationService.SuccessNotification(await _localizationService.GetResourceAsync("Account.CustomerAddresses.Added"));

            return RedirectToAction("AddressAdd", "DexpressCustomer");
        }

        //If we got this far, something failed, redisplay form
        await _addressModelFactory.PrepareAddressModelAsync(model.Address,
            address: null,
            excludeProperties: true,
            addressSettings: _addressSettings,
            loadCountries: async () => await _countryService.GetAllCountriesAsync((await _workContext.GetWorkingLanguageAsync()).Id),
            overrideAttributesXml: customAttributes);

        model.Address.Municipalities = await _dexpressService.GetAllMunicipalitiesAsync();

        return View("~/Plugins/Shipping.Dexpress/Views/Customer/AddressAdd.cshtml", model);
    }

    public virtual async Task<IActionResult> AddressEdit(int addressId)
    {
        var customer = await _workContext.GetCurrentCustomerAsync();
        if (!await _customerService.IsRegisteredAsync(customer))
            return Challenge();

        //find address (ensure that it belongs to the current customer)
        var address = await _customerService.GetCustomerAddressAsync(customer.Id, addressId);
        if (address == null)
            return RedirectToAction("Addresses", "DexpressCustomer");

        var model = new DexpressAddress();
        await _addressModelFactory.PrepareAddressModelAsync(model.Address,
            address: address,
            excludeProperties: false,
            addressSettings: _addressSettings,
            loadCountries: async () => await _countryService.GetAllCountriesAsync((await _workContext.GetWorkingLanguageAsync()).Id));

        model.Address.CountryId = 198; //Serbia
        model.Address.StateProvinceId = 1433; //Serbia

        model.Address.Municipalities = await _dexpressService.GetAllMunicipalitiesAsync();

        //pre-select the Dexpress municipality/town/street stored alongside this address,
        //and server-render the dependent town/street options so they show up selected
        var dexAddress = await _dexpressService.GetDexAddressByAddressIdAsync(addressId);
        if (dexAddress != null)
        {
            model.Address.MunicipalityId = dexAddress.MunicipalityId;
            model.Address.TownId = dexAddress.TownId;
            model.Address.StreetId = dexAddress.StreetId;
            model.Address.Towns = (await _dexpressService.GetTownsByMunicipalityIdAsync(dexAddress.MunicipalityId)).ToList();
            var streets = (await _dexpressService.GetStreetsByTownIdAsync(dexAddress.TownId)).ToList();
            model.Address.Streets = streets;

            //show only the house number in the free-text field; the street name is
            //re-prefixed on save (see ApplyDexpressLocationAsync), so this round-trips cleanly
            var street = streets.FirstOrDefault(s => s.SId == dexAddress.StreetId);
            if (street != null && !string.IsNullOrWhiteSpace(street.Name) &&
                !string.IsNullOrWhiteSpace(model.Address.Address1) &&
                model.Address.Address1.StartsWith(street.Name, StringComparison.OrdinalIgnoreCase))
            {
                model.Address.Address1 = model.Address.Address1[street.Name.Length..].Trim();
            }
        }

        return View("~/Plugins/Shipping.Dexpress/Views/Customer/AddressEdit.cshtml", model);
    }

    [HttpPost]
    public virtual async Task<IActionResult> AddressEdit(DexpressAddress model, IFormCollection form)
    {
        var customer = await _workContext.GetCurrentCustomerAsync();
        if (!await _customerService.IsRegisteredAsync(customer))
            return Challenge();

        //find address (ensure that it belongs to the current customer)
        var address = await _customerService.GetCustomerAddressAsync(customer.Id, model.Address.Id);
        if (address == null)
            return RedirectToAction("Addresses", "DexpressCustomer");

        //custom address attributes
        var customAttributes = await _addressAttributeParser.ParseCustomAttributesAsync(form, NopCommonDefaults.AddressAttributeControlName);
        var customAttributeWarnings = await _addressAttributeParser.GetAttributeWarningsAsync(customAttributes);
        foreach (var error in customAttributeWarnings)
        {
            ModelState.AddModelError("", error);
        }

        await ReconcileDexpressAddressValidationAsync(model.Address);

        if (ModelState.IsValid)
        {
            address = model.Address.ToEntity(address);
            address.CustomAttributes = customAttributes;
            //some validation
            if (address.CountryId == 0)
                address.CountryId = null;
            if (address.StateProvinceId == 0)
                address.StateProvinceId = null;

            await ApplyDexpressLocationAsync(address, model.Address);

            await _addressService.UpdateAddressAsync(address);

            //keep the Dexpress municipality/town/street side record in sync
            var dexAddress = await _dexpressService.GetDexAddressByAddressIdAsync(address.Id);
            if (dexAddress != null)
            {
                dexAddress.MunicipalityId = model.Address.MunicipalityId;
                dexAddress.TownId = model.Address.TownId;
                dexAddress.StreetId = model.Address.StreetId;
                await _dexpressService.UpdateDexAddressAsync(dexAddress);
            }
            else
            {
                await _dexpressService.InsertDexAddressAsync(new DexAddress
                {
                    AddressId = address.Id,
                    MunicipalityId = model.Address.MunicipalityId,
                    TownId = model.Address.TownId,
                    StreetId = model.Address.StreetId,
                });
            }

            _notificationService.SuccessNotification(await _localizationService.GetResourceAsync("Account.CustomerAddresses.Updated"));

            return RedirectToAction("Addresses", "DexpressCustomer");
        }

        //If we got this far, something failed, redisplay form
        await _addressModelFactory.PrepareAddressModelAsync(model.Address,
            address: address,
            excludeProperties: true,
            addressSettings: _addressSettings,
            loadCountries: async () => await _countryService.GetAllCountriesAsync((await _workContext.GetWorkingLanguageAsync()).Id),
            overrideAttributesXml: customAttributes);

        model.Address.Municipalities = await _dexpressService.GetAllMunicipalitiesAsync();
        model.Address.Towns = (await _dexpressService.GetTownsByMunicipalityIdAsync(model.Address.MunicipalityId)).ToList();
        model.Address.Streets = (await _dexpressService.GetStreetsByTownIdAsync(model.Address.TownId)).ToList();

        return View("~/Plugins/Shipping.Dexpress/Views/Customer/AddressEdit.cshtml", model);
    }

    /// <summary>
    /// Reconciles ModelState with the Dexpress address form, which hides City/Address2/Fax and repurposes
    /// the core Address1 column as the required "Broj" (house number). This is scoped to the two Dexpress
    /// POST actions so the store-wide <see cref="AddressSettings"/> is left untouched: it drops any
    /// requiredness errors the core AddressValidator raised for the hidden fields, and enforces that a
    /// house number ("Broj" → Address1) was supplied.
    /// </summary>
    protected virtual async Task ReconcileDexpressAddressValidationAsync(DexpressAddressModel address)
    {
        //the hidden fields are not rendered; drop any validation errors so they can't block the form
        ModelState.Remove($"{nameof(DexpressAddress.Address)}.{nameof(address.City)}");
        ModelState.Remove($"{nameof(DexpressAddress.Address)}.{nameof(address.Address2)}");
        ModelState.Remove($"{nameof(DexpressAddress.Address)}.{nameof(address.FaxNumber)}");

        //clear the core Address1 error (message/requiredness depends on store-wide settings) and enforce
        //"Broj" required here instead, so the rule is owned by the plugin and not by AddressSettings
        ModelState.Remove($"{nameof(DexpressAddress.Address)}.{nameof(address.Address1)}");
        if (string.IsNullOrWhiteSpace(address.Address1))
            ModelState.AddModelError($"{nameof(DexpressAddress.Address)}.{nameof(address.Address1)}",
                await _localizationService.GetResourceAsync("Plugins.Shipping.Dex.Address.Number"));

        //enforce the required Serbian phone format; the plugin owns the message so it renders under the input
        ModelState.Remove($"{nameof(DexpressAddress.Address)}.{nameof(address.PhoneNumber)}");
        var phone = address.PhoneNumber?.Trim();
        if (string.IsNullOrEmpty(phone) || !_phoneRegex.IsMatch(phone))
            ModelState.AddModelError($"{nameof(DexpressAddress.Address)}.{nameof(address.PhoneNumber)}",
                await _localizationService.GetResourceAsync("Plugins.Shipping.Dex.Address.PhoneNumberInvalid"));
    }

    /// <summary>
    /// Maps the selected Dexpress municipality/town/street onto the core Address so it passes
    /// IAddressService.IsAddressValidAsync (checkout only lists addresses that pass it): the town
    /// supplies City/ZipPostalCode, and the street name is prefixed onto the free-text house
    /// number so Address1 holds a complete street line. The Address1 prefixing is idempotent.
    /// </summary>
    protected virtual async Task ApplyDexpressLocationAsync(Address address, DexpressAddressModel model)
    {
        var towns = await _dexpressService.GetTownsByMunicipalityIdAsync(model.MunicipalityId);
        var town = towns.FirstOrDefault(t => t.TId == model.TownId);
        if (town != null)
        {
            address.City = town.Name;
            address.ZipPostalCode = town.PttNo.ToString();
        }

        var streets = await _dexpressService.GetStreetsByTownIdAsync(model.TownId);
        var street = streets.FirstOrDefault(s => s.SId == model.StreetId);
        if (street != null && !string.IsNullOrWhiteSpace(street.Name))
        {
            var houseNumber = (address.Address1 ?? string.Empty).Trim();
            address.Address1 = houseNumber.StartsWith(street.Name, StringComparison.OrdinalIgnoreCase)
                ? houseNumber
                : $"{street.Name} {houseNumber}".Trim();
        }
    }

    public virtual async Task<IActionResult> Addresses()
    {
        if (!await _customerService.IsRegisteredAsync(await _workContext.GetCurrentCustomerAsync()))
            return Challenge();

        var model = await _dexpressService.PrepareCustomerAddressListModelAsync();

        return View("~/Plugins/Shipping.Dexpress/Views/Customer/Addresses.cshtml", model);
    }
    
    [HttpPost]
    public virtual async Task<IActionResult> GetTownsByMunicipalityId(int municipalityId)
    {
        var towns = await _dexpressService.GetTownsByMunicipalityIdAsync(municipalityId);
        var result = towns.Select(x => new { id = x.TId, name = x.Name, pttNo = x.PttNo }).ToList();
        return Json(result);
    }
    
    [HttpPost]
    public virtual async Task<IActionResult> GetStreetsByTownId(int townId)
    {
        var streets = await _dexpressService.GetStreetsByTownIdAsync(townId);
        var result = streets.Select(x => new { id = x.SId, name = x.Name }).ToList();
        return Json(result);
    }
    
}