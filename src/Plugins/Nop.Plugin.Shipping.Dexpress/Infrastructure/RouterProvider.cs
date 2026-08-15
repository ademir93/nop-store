using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Nop.Web.Framework.Mvc.Routing;

namespace Nop.Plugin.Shipping.Dexpress.Infrastructure;

public class RouteProvider : IRouteProvider
{
    public void RegisterRoutes(IEndpointRouteBuilder endpointRouteBuilder)
    {
        // Public, anonymous endpoint D Express calls to push shipment status notifications
        endpointRouteBuilder.MapControllerRoute(
            name: "DexpressNotify",
            pattern: "api/Notify",
            defaults: new { controller = "DexpressNotify", action = "Notify" }
        );
    }

    public int Priority => 2; // must be higher than default routes
}
