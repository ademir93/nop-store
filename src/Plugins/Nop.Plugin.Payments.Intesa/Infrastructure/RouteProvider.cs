using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Nop.Web.Framework;
using Nop.Web.Framework.Mvc.Routing;

namespace Nop.Plugin.Payments.Intesa.Infrastructure;

/// <summary>
/// Represents the plugin route provider
/// </summary>
public class RouteProvider : IRouteProvider
{
    /// <summary>
    /// Register routes
    /// </summary>
    /// <param name="endpointRouteBuilder">Route builder</param>
    public void RegisterRoutes(IEndpointRouteBuilder endpointRouteBuilder)
    {
        endpointRouteBuilder.MapControllerRoute(name: IntesaDefaults.ConfigurationRouteName,
            pattern: "Admin/PaymentIntesa/Configure",
            defaults: new { controller = "PaymentIntesa", action = "Configure", area = AreaNames.ADMIN });

        //the customer is sent here after order placement; the action loads the order by GUID
        //and renders the auto-submitting form towards the bank
        endpointRouteBuilder.MapControllerRoute(name: IntesaDefaults.RedirectRouteName,
            pattern: IntesaDefaults.RedirectPath,
            defaults: new { controller = "IntesaGateway", action = "Redirect" });

        //bank callbacks (okUrl/failUrl): external POSTs through the customer's browser,
        //so the patterns are deliberately language-prefix free
        endpointRouteBuilder.MapControllerRoute(name: IntesaDefaults.SuccessRouteName,
            pattern: IntesaDefaults.SuccessPath,
            defaults: new { controller = "IntesaGateway", action = "Success" });

        endpointRouteBuilder.MapControllerRoute(name: IntesaDefaults.FailRouteName,
            pattern: IntesaDefaults.FailPath,
            defaults: new { controller = "IntesaGateway", action = "Fail" });

        //session-independent interstitial the callbacks redirect to (see IntesaGatewayController.Landing)
        endpointRouteBuilder.MapControllerRoute(name: IntesaDefaults.LandingRouteName,
            pattern: IntesaDefaults.LandingPath,
            defaults: new { controller = "IntesaGateway", action = "Landing" });

        //post-payment receipt page the landing interstitial forwards to (see IntesaGatewayController.Receipt)
        endpointRouteBuilder.MapControllerRoute(name: IntesaDefaults.ReceiptRouteName,
            pattern: IntesaDefaults.ReceiptPath,
            defaults: new { controller = "IntesaGateway", action = "Receipt" });
    }

    /// <summary>
    /// Gets a priority of route provider
    /// </summary>
    public int Priority => 0;
}
