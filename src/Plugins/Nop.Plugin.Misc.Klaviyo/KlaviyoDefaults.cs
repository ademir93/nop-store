using Nop.Core;

namespace Nop.Plugin.Misc.Klaviyo;

/// <summary>
/// Represents plugin constants
/// </summary>
public static class KlaviyoDefaults
{
    /// <summary>
    /// Gets the plugin system name
    /// </summary>
    public const string SystemName = "Misc.Klaviyo";

    /// <summary>
    /// Gets the configuration route name
    /// </summary>
    public const string ConfigurationRouteName = "Plugin.Misc.Klaviyo.Configure";

    /// <summary>
    /// Gets the cart recovery route name (link used in abandoned cart emails)
    /// </summary>
    public const string CartRecoveryRouteName = "Plugin.Misc.Klaviyo.RecoverCart";

    /// <summary>
    /// Gets a user agent used to request Klaviyo
    /// </summary>
    public static string UserAgent => $"nopCommerce-{NopVersion.CURRENT_VERSION}";

    /// <summary>
    /// Gets the source label stored on Klaviyo consent records
    /// </summary>
    public const string ConsentSource = "nopCommerce newsletter";

    #region API

    /// <summary>
    /// Gets the API base URL
    /// </summary>
    public const string ApiBaseUrl = "https://a.klaviyo.com/api/";

    /// <summary>
    /// Gets the API revision sent in the "revision" header
    /// </summary>
    public const string ApiRevision = "2026-10-15";

    /// <summary>
    /// Gets the JSON:API media type
    /// </summary>
    public const string JsonApiMediaType = "application/vnd.api+json";

    /// <summary>
    /// Gets the default request timeout
    /// </summary>
    public static TimeSpan RequestTimeout => TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets how many times a request is retried after a 429 or 5xx response
    /// </summary>
    public const int MaxRetries = 2;

    /// <summary>
    /// Gets the longest wait honoured from a Retry-After header
    /// </summary>
    public static TimeSpan MaxRetryDelay => TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the maximum profiles per bulk import job
    /// </summary>
    public const int BulkImportPageSize = 10000;

    /// <summary>
    /// Gets the maximum profiles per bulk subscribe job
    /// </summary>
    public const int BulkSubscribePageSize = 1000;

    #endregion

    #region Metric names

    public const string ViewedProductMetric = "Viewed Product";
    public const string AddedToCartMetric = "Added to Cart";
    public const string StartedCheckoutMetric = "Started Checkout";
    public const string PlacedOrderMetric = "Placed Order";
    public const string OrderedProductMetric = "Ordered Product";
    public const string FulfilledOrderMetric = "Fulfilled Order";
    public const string CanceledOrderMetric = "Canceled Order";
    public const string RefundedOrderMetric = "Refunded Order";

    #endregion

    #region Generic attributes

    /// <summary>
    /// Gets the attribute holding a hash of the profile fields last sent to Klaviyo
    /// </summary>
    public const string ProfileHashAttribute = "Klaviyo.ProfileHash";

    /// <summary>
    /// Gets the attribute holding the unique id of the last Started Checkout event sent
    /// </summary>
    public const string StartedCheckoutIdAttribute = "Klaviyo.StartedCheckoutId";

    /// <summary>
    /// Gets the order attribute marking a sent Fulfilled Order event
    /// </summary>
    public const string FulfilledSentAttribute = "Klaviyo.FulfilledSent";

    /// <summary>
    /// Gets the order attribute marking a sent Canceled Order event
    /// </summary>
    public const string CanceledSentAttribute = "Klaviyo.CanceledSent";

    /// <summary>
    /// Gets the order attribute marking a sent Refunded Order event
    /// </summary>
    public const string RefundedSentAttribute = "Klaviyo.RefundedSent";

    #endregion
}
