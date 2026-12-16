using Nop.Core.Configuration;

namespace Nop.Plugin.Misc.Klaviyo;

/// <summary>
/// Represents plugin settings
/// </summary>
public class KlaviyoSettings : ISettings
{
    /// <summary>
    /// Gets or sets the private API key (server-side calls)
    /// </summary>
    public string PrivateApiKey { get; set; }

    /// <summary>
    /// Gets or sets the public API key (site ID); read from the account when the private key is saved
    /// </summary>
    public string PublicApiKey { get; set; }

    /// <summary>
    /// Gets or sets the Klaviyo list that newsletter subscribers are added to
    /// </summary>
    public string NewsletterListId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to load klaviyo.js (sign-up forms, Active on Site, Viewed Product)
    /// </summary>
    public bool UseOnsiteScript { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to send cart, checkout and order events from the server
    /// </summary>
    public bool SendServerEvents { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to push customer profiles when they register or change
    /// </summary>
    public bool SyncProfiles { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to mirror newsletter subscriptions to the Klaviyo list
    /// </summary>
    public bool SyncNewsletter { get; set; }

    /// <summary>
    /// Gets or sets company names (comma-separated, case-insensitive) whose customers are never sent to Klaviyo (profiles, events, newsletter, browser identify)
    /// </summary>
    public string ExcludedCompanies { get; set; }

    /// <summary>
    /// Gets or sets the country calling code (digits only, e.g. 381) used to turn local phone numbers into E.164
    /// </summary>
    public string DefaultPhoneCountryCode { get; set; }

    /// <summary>
    /// Gets or sets the secret used to sign cart recovery links; generated on install
    /// </summary>
    public string CartLinkSecret { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to log request and response bodies for debugging
    /// </summary>
    public bool LogRequests { get; set; }
}
