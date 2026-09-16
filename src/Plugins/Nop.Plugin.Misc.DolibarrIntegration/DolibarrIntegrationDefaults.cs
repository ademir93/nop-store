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
    /// Gets a name of the HTTP header used to pass the Dolibarr API key
    /// </summary>
    public static string ApiKeyHeader => "DOLAPIKEY";

    /// <summary>
    /// Gets the timeout for outbound Dolibarr API requests - short enough that an unreachable or
    /// hanging ERP cannot hold checkout resources for the default HttpClient timeout (100s)
    /// </summary>
    public static TimeSpan RequestTimeout => TimeSpan.FromSeconds(10);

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
}
