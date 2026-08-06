using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Nop.Web.Framework.Mvc.Routing;

namespace Nop.Plugin.Shipping.Dexpress.Infrastructure;

public class RouteProvider : IRouteProvider
{
    public void RegisterRoutes(IEndpointRouteBuilder endpointRouteBuilder)
    {
        // Override the core GET/POST route
        endpointRouteBuilder.MapControllerRoute(
            name: "CustomerAddressAdd",
            pattern: "/customer/addressadd", // must include optional language
            defaults: new { controller = "DexpressCustomer", action = "AddressAdd" }
        );
        
        // Override the core GET/POST route
        endpointRouteBuilder.MapControllerRoute(
            name: "CustomerAddressAdd",
            pattern: "/customer/addresses", // must include optional language
            defaults: new { controller = "DexpressCustomer", action = "Addresses" }
        );

        // Override the core GET/POST AddressEdit route
        endpointRouteBuilder.MapControllerRoute(
            name: "CustomerAddressEdit",
            pattern: "/customer/addressedit/{addressId:min(0)}",
            defaults: new { controller = "DexpressCustomer", action = "AddressEdit" }
        );

        // Public, anonymous endpoint D Express calls to push shipment status notifications
        endpointRouteBuilder.MapControllerRoute(
            name: "DexpressNotify",
            pattern: "api/Notify",
            defaults: new { controller = "DexpressNotify", action = "Notify" }
        );
    }
    
    public int Priority => 2; // must be higher than default routes
}