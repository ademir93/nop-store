using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Nop.Web.Framework;
using Nop.Web.Framework.Mvc.Routing;

namespace Nop.Plugin.Misc.Klaviyo.Infrastructure;

/// <summary>
/// Represents plugin route provider
/// </summary>
public class RouteProvider : IRouteProvider
{
    public void RegisterRoutes(IEndpointRouteBuilder endpointRouteBuilder)
    {
        endpointRouteBuilder.MapControllerRoute(name: KlaviyoDefaults.ConfigurationRouteName,
            pattern: "Admin/Klaviyo/Configure",
            defaults: new { controller = "KlaviyoAdmin", action = "Configure", area = AreaNames.ADMIN });

        endpointRouteBuilder.MapControllerRoute(name: KlaviyoDefaults.CartRecoveryRouteName,
            pattern: "klaviyo/cart/{token}",
            defaults: new { controller = "KlaviyoCart", action = "Recover" });
    }

    public int Priority => 0;
}
