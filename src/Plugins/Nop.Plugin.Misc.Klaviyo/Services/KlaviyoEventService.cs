using Nop.Core;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Services.Catalog;
using Nop.Services.Common;
using Nop.Services.Customers;
using Nop.Services.Directory;
using Nop.Services.Discounts;
using Nop.Services.Media;
using Nop.Services.Orders;
using Nop.Services.Stores;
using Nop.Services.Tax;
using Nop.Web.Framework.Mvc.Routing;

namespace Nop.Plugin.Misc.Klaviyo.Services;

/// <summary>
/// Sends cart, checkout and order events to Klaviyo. These drive the abandoned cart and post-purchase flows.
/// </summary>
public class KlaviyoEventService
{
    #region Fields

    private readonly CurrencySettings _currencySettings;
    private readonly IAddressService _addressService;
    private readonly ICategoryService _categoryService;
    private readonly ICountryService _countryService;
    private readonly ICurrencyService _currencyService;
    private readonly ICustomerService _customerService;
    private readonly IDiscountService _discountService;
    private readonly IGenericAttributeService _genericAttributeService;
    private readonly IManufacturerService _manufacturerService;
    private readonly INopUrlHelper _nopUrlHelper;
    private readonly IOrderService _orderService;
    private readonly IPictureService _pictureService;
    private readonly IProductAttributeParser _productAttributeParser;
    private readonly IProductService _productService;
    private readonly IShoppingCartService _shoppingCartService;
    private readonly IStoreContext _storeContext;
    private readonly IStoreService _storeService;
    private readonly ITaxService _taxService;
    private readonly IWebHelper _webHelper;
    private readonly KlaviyoHttpClient _httpClient;
    private readonly KlaviyoProfileService _profileService;
    private readonly KlaviyoSettings _settings;

    private string _currencyCode;
    private readonly Dictionary<int, IList<string>> _categoryNames = new();
    private readonly Dictionary<int, string> _brandNames = new();

    #endregion

    #region Ctor

    public KlaviyoEventService(CurrencySettings currencySettings,
        IAddressService addressService,
        ICategoryService categoryService,
        ICountryService countryService,
        ICurrencyService currencyService,
        ICustomerService customerService,
        IDiscountService discountService,
        IGenericAttributeService genericAttributeService,
        IManufacturerService manufacturerService,
        INopUrlHelper nopUrlHelper,
        IOrderService orderService,
        IPictureService pictureService,
        IProductAttributeParser productAttributeParser,
        IProductService productService,
        IShoppingCartService shoppingCartService,
        IStoreContext storeContext,
        IStoreService storeService,
        ITaxService taxService,
        IWebHelper webHelper,
        KlaviyoHttpClient httpClient,
        KlaviyoProfileService profileService,
        KlaviyoSettings settings)
    {
        _currencySettings = currencySettings;
        _addressService = addressService;
        _categoryService = categoryService;
        _countryService = countryService;
        _currencyService = currencyService;
        _customerService = customerService;
        _discountService = discountService;
        _genericAttributeService = genericAttributeService;
        _manufacturerService = manufacturerService;
        _nopUrlHelper = nopUrlHelper;
        _orderService = orderService;
        _pictureService = pictureService;
        _productAttributeParser = productAttributeParser;
        _productService = productService;
        _shoppingCartService = shoppingCartService;
        _storeContext = storeContext;
        _storeService = storeService;
        _taxService = taxService;
        _webHelper = webHelper;
        _httpClient = httpClient;
        _profileService = profileService;
        _settings = settings;
    }

    #endregion

    #region Utilities

    private async Task<string> GetCurrencyCodeAsync()
    {
        return _currencyCode ??= (await _currencyService.GetCurrencyByIdAsync(_currencySettings.PrimaryStoreCurrencyId))?.CurrencyCode;
    }

    private async Task<IList<string>> GetCategoryNamesAsync(int productId)
    {
        if (_categoryNames.TryGetValue(productId, out var cached))
            return cached;

        var names = new List<string>();
        foreach (var productCategory in await _categoryService.GetProductCategoriesByProductIdAsync(productId))
        {
            if (await _categoryService.GetCategoryByIdAsync(productCategory.CategoryId) is { } category)
                names.Add(category.Name);
        }

        return _categoryNames[productId] = names;
    }

    private async Task<string> GetBrandNameAsync(int productId)
    {
        if (_brandNames.TryGetValue(productId, out var cached))
            return cached;

        var productManufacturer = (await _manufacturerService.GetProductManufacturersByProductIdAsync(productId)).FirstOrDefault();
        var manufacturer = productManufacturer is null ? null : await _manufacturerService.GetManufacturerByIdAsync(productManufacturer.ManufacturerId);

        return _brandNames[productId] = manufacturer?.Name;
    }

    /// <summary>
    /// Gets the store URL with a trailing slash; the order's store when known, otherwise the current one
    /// </summary>
    private async Task<string> GetStoreUrlAsync(int storeId = 0)
    {
        var store = storeId > 0 ? await _storeService.GetStoreByIdAsync(storeId) : null;
        store ??= await _storeContext.GetCurrentStoreAsync();

        var url = string.IsNullOrEmpty(store?.Url) ? _webHelper.GetStoreLocation() : store.Url;

        return url.EndsWith('/') ? url : url + "/";
    }

    private static string MakeAbsolute(string url, string storeUrl)
    {
        if (string.IsNullOrEmpty(url) || Uri.IsWellFormedUriString(url, UriKind.Absolute))
            return url;

        return storeUrl + url.TrimStart('/');
    }

    /// <summary>
    /// Builds the item fields shared by cart and order events
    /// </summary>
    private async Task<Dictionary<string, object>> BuildItemAsync(Product product, string attributesXml, int quantity,
        decimal unitPrice, decimal rowTotal, string storeUrl)
    {
        var combination = await _productAttributeParser.FindProductAttributeCombinationAsync(product, attributesXml);
        var picture = await _pictureService.GetProductPictureAsync(product, attributesXml);
        var (imageUrl, _) = await _pictureService.GetPictureUrlAsync(picture);

        return new Dictionary<string, object>
        {
            ["ProductID"] = product.Id.ToString(),
            ["SKU"] = string.IsNullOrEmpty(combination?.Sku) ? product.Sku : combination.Sku,
            ["ProductName"] = product.Name,
            ["Quantity"] = quantity,
            ["ItemPrice"] = Math.Round(unitPrice, 2),
            ["RowTotal"] = Math.Round(rowTotal, 2),
            ["ProductURL"] = MakeAbsolute(await _nopUrlHelper.RouteGenericUrlAsync(product), storeUrl),
            ["ImageURL"] = MakeAbsolute(imageUrl, storeUrl),
            ["Categories"] = await GetCategoryNamesAsync(product.Id),
            ["Brand"] = await GetBrandNameAsync(product.Id)
        };
    }

    private async Task<(List<Dictionary<string, object>> items, decimal total)> BuildCartItemsAsync(Customer customer, IList<ShoppingCartItem> cart)
    {
        var storeUrl = await GetStoreUrlAsync();
        var items = new List<Dictionary<string, object>>();
        var total = 0m;

        foreach (var cartItem in cart)
        {
            var product = await _productService.GetProductByIdAsync(cartItem.ProductId);
            if (product is null)
                continue;

            var (unitPriceExcl, _, _) = await _shoppingCartService.GetUnitPriceAsync(cartItem, true);
            var (unitPrice, _) = await _taxService.GetProductPriceAsync(product, unitPriceExcl, true, customer);
            var rowTotal = unitPrice * cartItem.Quantity;
            total += rowTotal;

            items.Add(await BuildItemAsync(product, cartItem.AttributesXml, cartItem.Quantity, unitPrice, rowTotal, storeUrl));
        }

        return (items, total);
    }

    private static Dictionary<string, object> BuildSummary(IList<Dictionary<string, object>> items)
    {
        //top-level arrays: Klaviyo can only filter segments and flows on top-level properties
        return new Dictionary<string, object>
        {
            ["ItemNames"] = items.Select(item => item["ProductName"]).Distinct().ToList(),
            ["Categories"] = items.SelectMany(item => (IList<string>)item["Categories"]).Distinct().ToList(),
            ["Brands"] = items.Select(item => item["Brand"] as string).Where(brand => !string.IsNullOrEmpty(brand)).Distinct().ToList(),
            ["Items"] = items
        };
    }

    private async Task<Dictionary<string, object>> BuildAddressAsync(int? addressId)
    {
        if (addressId is not > 0 || await _addressService.GetAddressByIdAsync(addressId.Value) is not { } address)
            return null;

        var country = address.CountryId is > 0 ? await _countryService.GetCountryByIdAsync(address.CountryId.Value) : null;

        return new Dictionary<string, object>
        {
            ["FirstName"] = address.FirstName,
            ["LastName"] = address.LastName,
            ["Company"] = address.Company,
            ["Address1"] = address.Address1,
            ["Address2"] = address.Address2,
            ["City"] = address.City,
            ["Zip"] = address.ZipPostalCode,
            ["Country"] = country?.Name,
            ["CountryCode"] = country?.TwoLetterIsoCode,
            ["Phone"] = address.PhoneNumber
        };
    }

    private async Task<KlaviyoProfile> GetOrderProfileAsync(Order order)
    {
        //the order's billing address may have no company even when the customer account has an excluded one
        if (await _profileService.IsExcludedAsync(await _customerService.GetCustomerByIdAsync(order.CustomerId)))
            return null;

        var billingAddress = await _addressService.GetAddressByIdAsync(order.BillingAddressId);
        var profile = await _profileService.BuildProfileAsync(billingAddress, order.CustomerLanguageId);
        if (profile is not null)
            return profile;

        return await _profileService.BuildProfileAsync(await _customerService.GetCustomerByIdAsync(order.CustomerId));
    }

    private async Task<(Dictionary<string, object> properties, List<Dictionary<string, object>> items)> BuildOrderPropertiesAsync(Order order)
    {
        var storeUrl = await GetStoreUrlAsync(order.StoreId);
        var items = new List<Dictionary<string, object>>();
        foreach (var orderItem in await _orderService.GetOrderItemsAsync(order.Id))
        {
            var product = await _productService.GetProductByIdAsync(orderItem.ProductId);
            if (product is not null)
                items.Add(await BuildItemAsync(product, orderItem.AttributesXml, orderItem.Quantity, orderItem.UnitPriceInclTax, orderItem.PriceInclTax, storeUrl));
        }

        var couponCodes = new List<string>();
        foreach (var usage in await _discountService.GetAllDiscountUsageHistoryAsync(orderId: order.Id))
        {
            if (await _discountService.GetDiscountByIdAsync(usage.DiscountId) is { RequiresCouponCode: true } discount && !string.IsNullOrEmpty(discount.CouponCode))
                couponCodes.Add(discount.CouponCode);
        }

        var properties = BuildSummary(items);
        properties["OrderId"] = order.CustomOrderNumber;
        properties["DiscountCode"] = string.Join(", ", couponCodes);
        properties["DiscountValue"] = Math.Round(order.OrderDiscount + order.OrderSubTotalDiscountInclTax, 2);
        properties["ShippingCost"] = Math.Round(order.OrderShippingInclTax, 2);
        properties["ShippingMethod"] = order.ShippingMethod;
        properties["PaymentMethod"] = order.PaymentMethodSystemName;
        properties["BillingAddress"] = await BuildAddressAsync(order.BillingAddressId);
        properties["ShippingAddress"] = await BuildAddressAsync(order.ShippingAddressId);
        properties["OrderURL"] = storeUrl + $"orderdetails/{order.Id}";

        return (properties, items);
    }

    private async Task SendAsync(string metric, KlaviyoProfile profile, IDictionary<string, object> properties,
        decimal? value, string uniqueId, DateTime? timeUtc)
    {
        if (profile is null)
            return;

        await _httpClient.PostAsync("events", KlaviyoPayloads.Event(metric, profile, properties, value,
            await GetCurrencyCodeAsync(), uniqueId, timeUtc, _settings.DefaultPhoneCountryCode));
    }

    private async Task SendOrderLifecycleEventAsync(Order order, string metric, decimal value, string sentAttribute, string reason = null)
    {
        if (await _genericAttributeService.GetAttributeAsync<bool>(order, sentAttribute))
            return;

        var (properties, _) = await BuildOrderPropertiesAsync(order);
        if (reason is not null)
            properties["Reason"] = reason;

        //same unique id as Placed Order, so Klaviyo can match them for customer lifetime value
        await SendAsync(metric, await GetOrderProfileAsync(order), properties, value, order.OrderGuid.ToString(), DateTime.UtcNow);
        await _genericAttributeService.SaveAttributeAsync(order, sentAttribute, true);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Gets the link that restores the customer's cart, used as CheckoutURL in abandoned cart emails
    /// </summary>
    public async Task<string> GetCartRecoveryUrlAsync(Customer customer)
    {
        var token = KlaviyoPayloads.CreateCartToken(customer.Id, _settings.CartLinkSecret);

        return await GetStoreUrlAsync() + $"klaviyo/cart/{token}";
    }

    /// <summary>
    /// Sends "Added to Cart" for a customer whose email is known
    /// </summary>
    public async Task SendAddedToCartAsync(ShoppingCartItem addedItem)
    {
        if (!_settings.SendServerEvents || addedItem.ShoppingCartType != ShoppingCartType.ShoppingCart)
            return;

        var customer = await _customerService.GetCustomerByIdAsync(addedItem.CustomerId);
        var profile = await _profileService.BuildProfileAsync(customer);
        if (profile is null)
            return;

        var cart = await _shoppingCartService.GetShoppingCartAsync(customer, ShoppingCartType.ShoppingCart, addedItem.StoreId);
        var (items, total) = await BuildCartItemsAsync(customer, cart);
        var added = items.FirstOrDefault(item => (string)item["ProductID"] == addedItem.ProductId.ToString());
        if (added is null)
            return;

        var properties = BuildSummary(items);
        properties["AddedItemProductName"] = added["ProductName"];
        properties["AddedItemProductID"] = added["ProductID"];
        properties["AddedItemSKU"] = added["SKU"];
        properties["AddedItemCategories"] = added["Categories"];
        properties["AddedItemImageURL"] = added["ImageURL"];
        properties["AddedItemURL"] = added["ProductURL"];
        properties["AddedItemPrice"] = added["ItemPrice"];
        properties["AddedItemQuantity"] = addedItem.Quantity;
        properties["CheckoutURL"] = await GetCartRecoveryUrlAsync(customer);

        await SendAsync(KlaviyoDefaults.AddedToCartMetric, profile, properties, total,
            $"{addedItem.Id}-{addedItem.Quantity}-{addedItem.UpdatedOnUtc.Ticks}", DateTime.UtcNow);
    }

    /// <summary>
    /// Sends "Started Checkout" (the abandoned cart flow trigger) once per distinct cart content.
    /// Needs an email: registered customers have one; guests get one when they enter the billing address.
    /// </summary>
    public async Task SendStartedCheckoutAsync(Customer customer)
    {
        if (!_settings.SendServerEvents || customer is null)
            return;

        var profile = await _profileService.BuildProfileAsync(customer);
        if (profile is null)
            return;

        var store = await _storeContext.GetCurrentStoreAsync();
        var cart = await _shoppingCartService.GetShoppingCartAsync(customer, ShoppingCartType.ShoppingCart, store.Id);
        if (!cart.Any())
            return;

        //the same cart is reported once; a changed cart starts a new checkout
        var cartKey = string.Join(';', cart.OrderBy(item => item.Id).Select(item => $"{item.Id}:{item.Quantity}:{item.AttributesXml}"));
        var uniqueId = $"{customer.Id}-{KlaviyoPayloads.Hash(profile.Email + cartKey)}";
        if (uniqueId == await _genericAttributeService.GetAttributeAsync<string>(customer, KlaviyoDefaults.StartedCheckoutIdAttribute, store.Id))
            return;

        var (items, total) = await BuildCartItemsAsync(customer, cart);
        var properties = BuildSummary(items);
        properties["CheckoutURL"] = await GetCartRecoveryUrlAsync(customer);

        await SendAsync(KlaviyoDefaults.StartedCheckoutMetric, profile, properties, total, uniqueId, DateTime.UtcNow);
        await _genericAttributeService.SaveAttributeAsync(customer, KlaviyoDefaults.StartedCheckoutIdAttribute, uniqueId, store.Id);
    }

    /// <summary>
    /// Sends "Placed Order" plus one "Ordered Product" per line
    /// </summary>
    public async Task SendPlacedOrderAsync(Order order)
    {
        if (!_settings.SendServerEvents)
            return;

        var profile = await GetOrderProfileAsync(order);
        if (profile is null)
            return;

        var (properties, items) = await BuildOrderPropertiesAsync(order);
        var orderId = order.OrderGuid.ToString();

        await SendAsync(KlaviyoDefaults.PlacedOrderMetric, profile, properties, order.OrderTotal, orderId, order.CreatedOnUtc);

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var itemProperties = new Dictionary<string, object>
            {
                ["OrderId"] = order.CustomOrderNumber,
                ["ProductID"] = item["ProductID"],
                ["SKU"] = item["SKU"],
                ["ProductName"] = item["ProductName"],
                ["Quantity"] = item["Quantity"],
                ["ProductURL"] = item["ProductURL"],
                ["ImageURL"] = item["ImageURL"],
                ["Categories"] = item["Categories"],
                ["ProductBrand"] = item["Brand"]
            };

            await SendAsync(KlaviyoDefaults.OrderedProductMetric, profile, itemProperties, (decimal)item["RowTotal"], $"{orderId}-{i}", order.CreatedOnUtc);
        }
    }

    /// <summary>
    /// Sends "Fulfilled Order" or "Canceled Order" when the order reaches that status
    /// </summary>
    public async Task SendOrderStatusChangedAsync(Order order, OrderStatus previousStatus)
    {
        if (!_settings.SendServerEvents || order.OrderStatus == previousStatus)
            return;

        switch (order.OrderStatus)
        {
            case OrderStatus.Complete:
                await SendOrderLifecycleEventAsync(order, KlaviyoDefaults.FulfilledOrderMetric, order.OrderTotal, KlaviyoDefaults.FulfilledSentAttribute);
                break;
            case OrderStatus.Cancelled:
                await SendOrderLifecycleEventAsync(order, KlaviyoDefaults.CanceledOrderMetric, order.OrderTotal, KlaviyoDefaults.CanceledSentAttribute, string.Empty);
                break;
        }
    }

    /// <summary>
    /// Sends "Refunded Order" once the order is fully refunded
    /// </summary>
    public async Task SendRefundedOrderAsync(Order order)
    {
        if (!_settings.SendServerEvents || order.PaymentStatus != PaymentStatus.Refunded)
            return;

        await SendOrderLifecycleEventAsync(order, KlaviyoDefaults.RefundedOrderMetric, order.RefundedAmount, KlaviyoDefaults.RefundedSentAttribute);
    }

    #endregion
}
