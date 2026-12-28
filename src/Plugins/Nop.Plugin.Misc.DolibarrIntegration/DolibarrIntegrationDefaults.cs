namespace Nop.Plugin.Misc.DolibarrIntegration;

/// <summary>
/// Represents plugin constants
/// </summary>
public class DolibarrIntegrationDefaults
{
    /// <summary>
    /// Gets a plugin system name
    /// </summary>
    public static string SystemName => "Misc.DolibarrIntegration";

    /// <summary>
    /// Gets the default name of the product attribute that represents size
    /// </summary>
    public static string DefaultSizeAttributeName => "Veličina";

    /// <summary>
    /// Gets a name, type and period (in seconds) of the product synchronization task
    /// </summary>
    public static (string Name, string Type, int Period) SyncProductsTask =>
        ("sync_products", "Nop.Plugin.Misc.DolibarrIntegration.Services.SyncProductsTask", 300);

    /// <summary>
    /// Gets a name, type and period (in seconds) of the task that drains pending pushes to Dolibarr
    /// </summary>
    public static (string Name, string Type, int Period) DrainPendingPushesTask =>
        ("drain_pending_pushes", "Nop.Plugin.Misc.DolibarrIntegration.Services.DrainPendingPushesTask", 300);

    /// <summary>
    /// Gets the default number of orders drained to Dolibarr per scheduled run
    /// </summary>
    public static int DefaultDrainBatchSize => 50;

    /// <summary>
    /// Gets the default number of delivery attempts allowed before a row is parked as failed
    /// </summary>
    public static int DefaultMaxAttempts => 5;

    /// <summary>
    /// Gets the default base delay, in seconds, before a failed row's first retry
    /// </summary>
    public static int DefaultRetryBackoffBaseSeconds => 60;

    /// <summary>
    /// Gets the default maximum delay, in seconds, the exponential backoff can grow to
    /// </summary>
    public static int DefaultRetryBackoffMaxSeconds => 3600;

    /// <summary>
    /// Gets a name of the HTTP header used to pass the Dolibarr API key
    /// </summary>
    public static string ApiKeyHeader => "DOLAPIKEY";

    /// <summary>
    /// Gets the name of the named HTTP client used to build a <see cref="Services.DolibarrHttpClient"/> for
    /// settings that are not (or not yet) saved - e.g. the admin Test connection button. Shares the same
    /// proxy configuration as the DI-registered typed client, so a test reflects the same network path a
    /// real push would take
    /// </summary>
    public static string TestConnectionHttpClientName => "Nop.Plugin.Misc.DolibarrIntegration.TestConnection";

    /// <summary>
    /// Gets the timeout for outbound Dolibarr API requests - short enough that an unreachable or
    /// hanging ERP cannot hold checkout resources for the default HttpClient timeout (100s)
    /// </summary>
    public static TimeSpan RequestTimeout => TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets how long a claimed row stays claimed before another drain run is allowed to reclaim it. Well
    /// above <see cref="RequestTimeout"/> plus a database write, so it only ever kicks in for a run that
    /// crashed or failed to persist its outcome - never for one still legitimately in flight. A reclaimed
    /// row that was in fact already delivered is harmless: Dolibarr reports it as already completed
    /// </summary>
    public static TimeSpan ClaimLeaseDuration => TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets a relative path of the status endpoint
    /// </summary>
    public static string StatusPath => "api/index.php/nopcommerce/status";

    /// <summary>
    /// Gets a relative path of the pending stock transfers endpoint
    /// </summary>
    public static string PendingTransfersPath => "api/index.php/nopcommerce/transfers/pending";

    /// <summary>
    /// Gets a relative path of the single stock transfer endpoint
    /// </summary>
    /// <param name="transferId">Transfer id</param>
    public static string TransferPath(int transferId) => $"api/index.php/nopcommerce/transfers/{transferId}";

    /// <summary>
    /// Gets a relative path of the stock transfer acknowledgement endpoint
    /// </summary>
    /// <param name="transferId">Transfer id</param>
    public static string TransferAckPath(int transferId) => $"api/index.php/nopcommerce/transfers/{transferId}/ack";

    /// <summary>
    /// Gets a relative path of the order completed (paid) endpoint
    /// </summary>
    public static string OrderCompletedPath => "api/index.php/nopcommerce/order_completed";

    /// <summary>
    /// Gets a relative path of the order reversal (cancellation/refund/return) endpoint
    /// </summary>
    public static string OrderReversalPath => "api/index.php/nopcommerce/order_reversal";

    /// <summary>
    /// Gets the name of the header that carries the key of the reports
    /// </summary>
    public static string ReportsKeyHeader => "X-Reports-Key";

    /// <summary>
    /// Gets the shortest accepted key of the reports
    /// </summary>
    public static int ReportsKeyMinLength => 32;

    /// <summary>
    /// Gets the route name and the path of the reports Dolibarr reads
    /// </summary>
    public static (string Name, string Pattern) ReportsRoute => ("Plugin.Misc.DolibarrIntegration.Reports", "dolibarr/reports/{action}");
}
