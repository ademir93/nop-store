using Microsoft.AspNetCore.Mvc;
using Nop.Web.Framework.Components;

namespace Nop.Plugin.Payments.Intesa.Components;

/// <summary>
/// Represents the view component that renders the accepted card and security logos
/// </summary>
public class PaymentIconsViewComponent : NopViewComponent
{
    /// <summary>
    /// Invoke the view component
    /// </summary>
    /// <param name="widgetZone">Widget zone</param>
    /// <param name="additionalData">Additional data</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the view component result
    /// </returns>
    public Task<IViewComponentResult> InvokeAsync(string widgetZone, object additionalData)
    {
        return Task.FromResult<IViewComponentResult>(View("~/Plugins/Payments.Intesa/Views/PaymentIcons.cshtml"));
    }
}
