using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Payments.Intesa.Models;
using Nop.Services.Localization;
using Nop.Web.Framework.Components;

namespace Nop.Plugin.Payments.Intesa.Components;

/// <summary>
/// Represents the view component that renders the "payment info" checkout step in the public store
/// </summary>
public class PaymentInfoViewComponent : NopViewComponent
{
    protected readonly ILocalizationService _localizationService;

    public PaymentInfoViewComponent(ILocalizationService localizationService)
    {
        _localizationService = localizationService;
    }

    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var model = new PaymentInfoModel
        {
            DescriptionText = await _localizationService.GetResourceAsync("Plugins.Payments.Intesa.PaymentInfo.Description")
        };

        return View("~/Plugins/Payments.Intesa/Views/PaymentInfo.cshtml", model);
    }
}
