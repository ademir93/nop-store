using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Nop.Core;
using Nop.Plugin.Shipping.Dexpress.Services;
using Nop.Services.Common;
using Nop.Services.Localization;
using Nop.Web.Framework;
using Nop.Web.Models.Common;

namespace Nop.Plugin.Shipping.Dexpress.Infrastructure;

/// <summary>
/// Global MVC filter that reconciles the public address forms with the Dexpress address widget.
/// It only ever engages on a non-admin POST whose form carries a complete Dexpress
/// municipality/town/street selection (all three ids under the SAME model prefix); every other
/// request in the app is left completely untouched. Two responsibilities:
/// 1. BEFORE the action: the widget hides the core City row and mirrors the selected town into
///    City/ZipPostalCode with JS, so as a safety net the City requiredness error of exactly that
///    model prefix is dropped from ModelState (the values are re-filled server-side after the save).
/// 2. AFTER the action: checkout's four address save actions call IAddressService.FindAddress
///    first and on a match REUSE the existing Address without insert/update - no entity event
///    fires, so the <see cref="EventConsumer"/> never sees the new Dexpress selection. For those
///    actions the selection is persisted here, against the address the action actually assigned
///    to the customer.
/// </summary>
public class DexpressAddressFilter : IAsyncActionFilter
{
    //checkout actions (C# method names; [ActionName] aliases don't apply to MethodInfo.Name) that
    //may reuse an existing Address, keyed to which customer address id they assign
    private static readonly HashSet<string> _billingActionNames = new(StringComparer.Ordinal) { "NewBillingAddress", "OpcSaveBilling" };
    private static readonly HashSet<string> _shippingActionNames = new(StringComparer.Ordinal) { "NewShippingAddress", "OpcSaveShipping" };

    //required Serbian phone format: 381 + landline (381[1-9] + 7-8 digits) or mobile (38167 + 6-8 digits)
    private static readonly Regex _phoneRegex =
        new(@"^(381[1-9][0-9]{7,8}|38167[0-9]{6,8})$", RegexOptions.Compiled);

    private readonly IAddressService _addressService;
    private readonly IDexpressService _dexpressService;
    private readonly ILocalizationService _localizationService;
    private readonly IWorkContext _workContext;

    public DexpressAddressFilter(
        IAddressService addressService,
        IDexpressService dexpressService,
        ILocalizationService localizationService,
        IWorkContext workContext)
    {
        _addressService = addressService;
        _dexpressService = dexpressService;
        _localizationService = localizationService;
        _workContext = workContext;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext.Request;

        //admin address forms never render the widget - engaging there would turn the ModelState
        //forgiveness below into a validation bypass for crafted admin POSTs
        var carriesDexpressLocation = false;
        string dexpressPrefix = null;
        if (HttpMethods.IsPost(request.Method) && request.HasFormContentType && !IsAdminArea(context))
            carriesDexpressLocation = DexpressService.TryGetDexpressLocation(request.Form, out dexpressPrefix, out _, out _, out _);

        if (carriesDexpressLocation)
        {
            //forgive ONLY the hidden/mirrored City field, and only for the exact model prefix the
            //Dexpress ids were posted under - never other models or other fields, and
            //ApplyDexpressLocationAsync refuses to leave City/Zip empty afterwards
            context.ModelState.Remove($"{dexpressPrefix}City");

            //the widget fixes Country/StateProvince to Serbia via id-less hidden inputs, but core
            //one-page-checkout JS blanks every hidden input of the new-address form on redisplay,
            //so CountryId can post empty and trip the core Country.Required rule. The values are
            //not customer input at all (Dexpress ships only within Serbia), so drop the stale
            //errors and force the bound model back to the fixed ids the widget itself posts
            context.ModelState.Remove($"{dexpressPrefix}CountryId");
            context.ModelState.Remove($"{dexpressPrefix}StateProvinceId");
            var addressModel = FindAddressModel(context, dexpressPrefix);
            if (addressModel != null)
            {
                addressModel.CountryId = DexpressDefaults.SerbiaCountryId;
                addressModel.StateProvinceId = DexpressDefaults.SerbiaStateProvinceId;
            }

            //enforce the required Serbian phone format on the same model prefix; the plugin owns the
            //message (core's own PhoneNumber errors are replaced), and adding the error under the
            //exact "<prefix>PhoneNumber" key makes it render next to the input on redisplay
            var phoneKey = $"{dexpressPrefix}PhoneNumber";
            context.ModelState.Remove(phoneKey);
            var phone = request.Form[phoneKey].ToString().Trim();
            if (string.IsNullOrEmpty(phone) || !_phoneRegex.IsMatch(phone))
            {
                //the resource is seeded on install/update, but a store that missed the update path
                //must never see the raw lower-cased key - fall back to the hardcoded message
                var workingLanguage = await _workContext.GetWorkingLanguageAsync();
                context.ModelState.AddModelError(phoneKey,
                    await _localizationService.GetResourceAsync("Plugins.Shipping.Dex.Address.PhoneNumberInvalid",
                        workingLanguage.Id, defaultValue: "Neispravan format broja telefona. Primer: 381641234567."));
            }
        }

        var executedContext = await next();

        //checkout's address-reuse path (see class summary). Only when the action itself completed
        //cleanly: no exception and no ModelState failure (a failure means the address was not
        //(re)assigned and the form is being redisplayed).
        if (carriesDexpressLocation
            && executedContext.Exception == null
            && context.ModelState.IsValid
            && TryGetCheckoutAddressKind(context, out var isBillingAction))
        {
            var customer = await _workContext.GetCurrentCustomerAsync();
            var addressId = (isBillingAction ? customer.BillingAddressId : customer.ShippingAddressId) ?? 0;
            if (addressId > 0)
            {
                var address = await _addressService.GetAddressByIdAsync(addressId);

                //idempotent per request: the HttpContext.Items guard inside makes this a no-op
                //when the EventConsumer already handled this address (insert / genuine update),
                //and the same guard makes the consumer a no-op when this filter ran first
                if (address != null)
                    await _dexpressService.PersistDexpressLocationFromFormAsync(address);
            }
        }
    }

    /// <summary>
    /// Finds the bound <see cref="AddressModel"/> the Dexpress ids were posted for: the prefix is
    /// the model binding path ("" for a root AddressModel argument, "Address." /
    /// "BillingNewAddress." / "ShippingNewAddress." for one nested in a page model), so walk that
    /// path through each action argument.
    /// </summary>
    private static AddressModel FindAddressModel(ActionExecutingContext context, string prefix)
    {
        var segments = (prefix ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries);

        foreach (var argument in context.ActionArguments.Values)
        {
            var current = argument;
            foreach (var segment in segments)
                current = current?.GetType().GetProperty(segment)?.GetValue(current);

            if (current is AddressModel addressModel)
                return addressModel;
        }

        return null;
    }

    private static bool IsAdminArea(ActionExecutingContext context)
    {
        return context.RouteData.Values.TryGetValue("area", out var area)
               && string.Equals(area?.ToString(), AreaNames.ADMIN, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True only for the four Checkout address save actions; identified by controller + action
    /// method name, never guessed from the form contents.
    /// </summary>
    private static bool TryGetCheckoutAddressKind(ActionExecutingContext context, out bool isBillingAction)
    {
        isBillingAction = false;

        if (context.ActionDescriptor is not ControllerActionDescriptor descriptor)
            return false;

        if (!string.Equals(descriptor.ControllerName, "Checkout", StringComparison.OrdinalIgnoreCase))
            return false;

        if (_billingActionNames.Contains(descriptor.MethodInfo.Name))
        {
            isBillingAction = true;
            return true;
        }

        return _shippingActionNames.Contains(descriptor.MethodInfo.Name);
    }
}
