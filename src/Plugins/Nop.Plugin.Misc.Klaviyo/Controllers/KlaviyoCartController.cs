using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Core.Domain.Orders;
using Nop.Core.Http;
using Nop.Plugin.Misc.Klaviyo.Services;
using Nop.Services.Catalog;
using Nop.Services.Customers;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Web.Framework.Controllers;

namespace Nop.Plugin.Misc.Klaviyo.Controllers;

/// <summary>
/// Opens the cart from an abandoned cart email. On another device or browser, the items are copied
/// into the visitor's current cart; the visitor is not signed in.
/// </summary>
public class KlaviyoCartController : BasePluginController
{
    #region Fields

    private readonly ICustomerService _customerService;
    private readonly ILogger _logger;
    private readonly IProductService _productService;
    private readonly IShoppingCartService _shoppingCartService;
    private readonly IStoreContext _storeContext;
    private readonly IWorkContext _workContext;
    private readonly KlaviyoSettings _settings;

    #endregion

    #region Ctor

    public KlaviyoCartController(ICustomerService customerService,
        ILogger logger,
        IProductService productService,
        IShoppingCartService shoppingCartService,
        IStoreContext storeContext,
        IWorkContext workContext,
        KlaviyoSettings settings)
    {
        _customerService = customerService;
        _logger = logger;
        _productService = productService;
        _shoppingCartService = shoppingCartService;
        _storeContext = storeContext;
        _workContext = workContext;
        _settings = settings;
    }

    #endregion

    #region Methods

    public async Task<IActionResult> Recover(string token)
    {
        if (!KlaviyoPayloads.TryReadCartToken(token, _settings.CartLinkSecret, out var ownerId))
            return RedirectToRoute(NopRouteNames.General.CART);

        var current = await _workContext.GetCurrentCustomerAsync();
        if (current.Id == ownerId)
            return RedirectToRoute(NopRouteNames.General.CART);

        var owner = await _customerService.GetCustomerByIdAsync(ownerId);
        if (owner is null || owner.Deleted)
            return RedirectToRoute(NopRouteNames.General.CART);

        try
        {
            var store = await _storeContext.GetCurrentStoreAsync();
            var sourceCart = await _shoppingCartService.GetShoppingCartAsync(owner, ShoppingCartType.ShoppingCart, store.Id);
            var currentCart = await _shoppingCartService.GetShoppingCartAsync(current, ShoppingCartType.ShoppingCart, store.Id);

            foreach (var item in sourceCart)
            {
                var product = await _productService.GetProductByIdAsync(item.ProductId);
                if (product is null)
                    continue;

                //opening the link twice must not double the quantities
                if (await _shoppingCartService.FindShoppingCartItemInTheCartAsync(currentCart, ShoppingCartType.ShoppingCart,
                        product, item.AttributesXml, item.CustomerEnteredPrice, item.RentalStartDateUtc, item.RentalEndDateUtc) is not null)
                    continue;

                await _shoppingCartService.AddToCartAsync(current, product, ShoppingCartType.ShoppingCart, store.Id,
                    item.AttributesXml, item.CustomerEnteredPrice, item.RentalStartDateUtc, item.RentalEndDateUtc, item.Quantity);
            }
        }
        catch (Exception exception)
        {
            await _logger.ErrorAsync($"{KlaviyoDefaults.SystemName}: cart recovery failed: {exception.Message}", exception);
        }

        return RedirectToRoute(NopRouteNames.General.CART);
    }

    #endregion
}
