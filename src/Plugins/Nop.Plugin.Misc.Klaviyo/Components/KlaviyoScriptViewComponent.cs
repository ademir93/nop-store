using System.Text;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using Newtonsoft.Json;
using Nop.Core;
using Nop.Core.Domain.Catalog;
using Nop.Services.Customers;
using Nop.Plugin.Misc.Klaviyo.Services;
using Nop.Web.Framework.Components;
using Nop.Web.Framework.Infrastructure;
using Nop.Web.Framework.Mvc.Routing;
using Nop.Web.Models.Catalog;

namespace Nop.Plugin.Misc.Klaviyo.Components;

/// <summary>
/// Renders klaviyo.js (sign-up forms, Active on Site), identifies signed-in customers and tracks Viewed Product
/// </summary>
public class KlaviyoScriptViewComponent : NopViewComponent
{
    #region Fields

    //Klaviyo's loader: defines window.klaviyo before klaviyo.js arrives, so calls made earlier are queued
    private const string ObjectSnippet = "!function(){if(!window.klaviyo){window._klOnsite=window._klOnsite||[];try{window.klaviyo=new Proxy({},{get:function(n,i){return\"push\"===i?function(){var n;(n=window._klOnsite).push.apply(n,arguments)}:function(){for(var n=arguments.length,o=new Array(n),w=0;w<n;w++)o[w]=arguments[w];var t=\"function\"==typeof o[o.length-1]?o.pop():void 0,e=new Promise((function(n){window._klOnsite.push([i].concat(o,[function(i){t&&t(i),n(i)}]))}));return e}}})}catch(n){window.klaviyo=window.klaviyo||[],window.klaviyo.push=function(){var n;(n=window._klOnsite).push.apply(n,arguments)}}}}();";

    private static readonly JsonSerializerSettings _jsonSettings = new()
    {
        //escapes <, >, & and quotes so values can't close the script tag
        StringEscapeHandling = StringEscapeHandling.EscapeHtml,
        NullValueHandling = NullValueHandling.Ignore
    };

    private readonly ICustomerService _customerService;
    private readonly INopUrlHelper _nopUrlHelper;
    private readonly IWebHelper _webHelper;
    private readonly IWorkContext _workContext;
    private readonly KlaviyoProfileService _profileService;
    private readonly KlaviyoSettings _settings;

    #endregion

    #region Ctor

    public KlaviyoScriptViewComponent(ICustomerService customerService,
        INopUrlHelper nopUrlHelper,
        IWebHelper webHelper,
        IWorkContext workContext,
        KlaviyoProfileService profileService,
        KlaviyoSettings settings)
    {
        _customerService = customerService;
        _nopUrlHelper = nopUrlHelper;
        _webHelper = webHelper;
        _workContext = workContext;
        _profileService = profileService;
        _settings = settings;
    }

    #endregion

    #region Utilities

    private async Task<string> RenderHeadAsync()
    {
        var script = new StringBuilder();
        script.AppendLine($"<script async type=\"text/javascript\" src=\"https://static.klaviyo.com/onsite/js/{Uri.EscapeDataString(_settings.PublicApiKey)}/klaviyo.js\"></script>");
        script.Append("<script type=\"text/javascript\">").Append(ObjectSnippet);

        var customer = await _workContext.GetCurrentCustomerAsync();
        if (!string.IsNullOrWhiteSpace(customer.Email) && await _customerService.IsRegisteredAsync(customer) && !await _profileService.IsExcludedAsync(customer))
        {
            var identity = new Dictionary<string, string>
            {
                ["email"] = customer.Email,
                ["first_name"] = string.IsNullOrWhiteSpace(customer.FirstName) ? null : customer.FirstName,
                ["last_name"] = string.IsNullOrWhiteSpace(customer.LastName) ? null : customer.LastName
            };
            script.Append($"klaviyo.identify({JsonConvert.SerializeObject(identity, _jsonSettings)});");
        }

        script.AppendLine("</script>");

        return script.ToString();
    }

    private async Task<string> RenderViewedProductAsync(ProductDetailsModel product)
    {
        var url = await _nopUrlHelper.RouteGenericUrlAsync<Product>(new { product.SeName }, _webHelper.GetCurrentRequestProtocol());
        var item = new Dictionary<string, object>
        {
            ["ProductName"] = product.Name,
            ["ProductID"] = product.Id.ToString(),
            ["SKU"] = product.Sku,
            ["Categories"] = product.Breadcrumb?.CategoryBreadcrumb?.Select(category => category.Name).ToList(),
            ["ImageURL"] = product.DefaultPictureModel?.FullSizeImageUrl ?? product.DefaultPictureModel?.ImageUrl,
            ["URL"] = url,
            ["Brand"] = product.ProductManufacturers?.FirstOrDefault()?.Name,
            ["Price"] = product.ProductPrice?.PriceValue,
            ["CompareAtPrice"] = product.ProductPrice?.OldPriceValue
        };

        //Recently Viewed Items feed uses its own field names
        var viewedItem = new Dictionary<string, object>
        {
            ["Title"] = product.Name,
            ["ItemId"] = product.Id.ToString(),
            ["Categories"] = item["Categories"],
            ["ImageUrl"] = item["ImageURL"],
            ["Url"] = url,
            ["Metadata"] = new Dictionary<string, object> { ["Brand"] = item["Brand"], ["Price"] = item["Price"], ["CompareAtPrice"] = item["CompareAtPrice"] }
        };

        var itemJson = JsonConvert.SerializeObject(item, _jsonSettings);
        var viewedItemJson = JsonConvert.SerializeObject(viewedItem, _jsonSettings);

        return $"<script type=\"text/javascript\">klaviyo.track(\"{KlaviyoDefaults.ViewedProductMetric}\", {itemJson});klaviyo.trackViewedItem({viewedItemJson});</script>";
    }

    #endregion

    #region Methods

    public async Task<IViewComponentResult> InvokeAsync(string widgetZone, object additionalData)
    {
        if (!_settings.UseOnsiteScript || string.IsNullOrEmpty(_settings.PublicApiKey))
            return Content(string.Empty);

        string script = null;

        if (widgetZone.Equals(PublicWidgetZones.HeadHtmlTag, StringComparison.InvariantCultureIgnoreCase))
            script = await RenderHeadAsync();
        else if (widgetZone.Equals(PublicWidgetZones.ProductDetailsBottom, StringComparison.InvariantCultureIgnoreCase) && additionalData is ProductDetailsModel product)
            script = await RenderViewedProductAsync(product);

        return string.IsNullOrEmpty(script)
            ? Content(string.Empty)
            : new HtmlContentViewComponentResult(new HtmlString(script));
    }

    #endregion
}
