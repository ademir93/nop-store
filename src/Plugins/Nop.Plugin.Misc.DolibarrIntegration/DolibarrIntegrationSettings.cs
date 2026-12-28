using Nop.Core.Configuration;

namespace Nop.Plugin.Misc.DolibarrIntegration;

/// <summary>
/// Represents plugin settings
/// </summary>
public class DolibarrIntegrationSettings : ISettings
{
    /// <summary>
    /// Gets or sets a value indicating whether the integration is enabled
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the Dolibarr API URL
    /// </summary>
    public string Url { get; set; }

    /// <summary>
    /// Gets or sets the Dolibarr API token
    /// </summary>
    public string Token { get; set; }

    /// <summary>
    /// Gets or sets the id of the nopCommerce warehouse used for stock synchronization
    /// </summary>
    public int WarehouseId { get; set; }

    /// <summary>
    /// Gets or sets the name of the product attribute that represents size, sent to Dolibarr on order paid
    /// </summary>
    public string SizeAttributeName { get; set; }

    /// <summary>
    /// Gets or sets the key Dolibarr sends to read the reports of this shop. Empty turns the reports off
    /// </summary>
    public string ReportsKey { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of orders drained to Dolibarr per scheduled run
    /// </summary>
    public int DrainBatchSize { get; set; }

    /// <summary>
    /// Gets or sets the number of delivery attempts allowed before a row is parked as failed and no
    /// longer retried automatically
    /// </summary>
    public int MaxAttempts { get; set; }

    /// <summary>
    /// Gets or sets the base delay, in seconds, before a failed row's first retry; later retries back off
    /// exponentially from this value
    /// </summary>
    public int RetryBackoffBaseSeconds { get; set; }

    /// <summary>
    /// Gets or sets the maximum delay, in seconds, the exponential backoff can grow to
    /// </summary>
    public int RetryBackoffMaxSeconds { get; set; }
}
