using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using Newtonsoft.Json;
using Nop.Core;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Status;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;
using Nop.Plugin.Misc.DolibarrIntegration.Exceptions;
using Nop.Services.Logging;

namespace Nop.Plugin.Misc.DolibarrIntegration.Services;

/// <summary>
/// Represents HTTP client to request the Dolibarr API
/// </summary>
public class DolibarrHttpClient
{
    #region Fields

    protected readonly HttpClient _httpClient;
    protected readonly ILogger _logger;

    #endregion

    #region Ctor

    public DolibarrHttpClient(HttpClient httpClient, DolibarrIntegrationSettings dolibarrIntegrationSettings, ILogger logger)
    {
        _httpClient = httpClient;
        _logger = logger;

        //an unreachable or hanging Dolibarr must not hold checkout resources for the default
        //HttpClient timeout (100s)
        httpClient.Timeout = DolibarrIntegrationDefaults.RequestTimeout;

        //never throw from here: an empty, malformed or otherwise unusable base URL must not break
        //whatever is being constructed (e.g. the order-paid event consumer), see IsConfigured
        if (!IsValidBaseUrl(dolibarrIntegrationSettings?.Url, out var baseUri))
            return;

        var baseUrl = baseUri.AbsoluteUri.EndsWith('/') ? baseUri.AbsoluteUri : baseUri.AbsoluteUri + "/";

        httpClient.BaseAddress = new Uri(baseUrl);
        httpClient.DefaultRequestHeaders.Add(HeaderNames.Accept, MimeTypes.ApplicationJson);
        httpClient.DefaultRequestHeaders.Add(DolibarrIntegrationDefaults.ApiKeyHeader, dolibarrIntegrationSettings.Token ?? string.Empty);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get whether the given URL is a usable Dolibarr API base URL (absolute, http or https)
    /// </summary>
    /// <param name="url">The URL to validate</param>
    /// <param name="baseUri">The parsed URI, when valid</param>
    /// <returns>true if the URL is valid; otherwise false</returns>
    public static bool IsValidBaseUrl(string url, out Uri baseUri)
    {
        baseUri = null;

        return !string.IsNullOrWhiteSpace(url)
            && Uri.TryCreate(url, UriKind.Absolute, out baseUri)
            && (baseUri.Scheme == Uri.UriSchemeHttp || baseUri.Scheme == Uri.UriSchemeHttps);
    }

    /// <summary>
    /// Describe a base URL for log entries: scheme, host and port only - never the path, and never any
    /// credentials embedded in the URL
    /// </summary>
    /// <param name="url">The URL to describe</param>
    /// <returns>The description, or "invalid" when the URL is not a usable base URL</returns>
    public static string DescribeBaseUrl(string url)
    {
        return IsValidBaseUrl(url, out var baseUri) ? $"{baseUri.Scheme}://{baseUri.Host}:{baseUri.Port}" : "invalid";
    }

    /// <summary>
    /// Get whether the integration is enabled and holds a usable base URL
    /// </summary>
    /// <param name="dolibarrIntegrationSettings">Plugin settings</param>
    /// <returns>true if the integration is configured; otherwise false</returns>
    public static bool IsConfigured(DolibarrIntegrationSettings dolibarrIntegrationSettings)
    {
        return dolibarrIntegrationSettings is not null
            && dolibarrIntegrationSettings.Enabled
            && IsValidBaseUrl(dolibarrIntegrationSettings.Url, out _);
    }

    /// <summary>
    /// Get the Dolibarr connector status - the live call behind the admin configuration screen's Test
    /// connection button
    /// </summary>
    /// <returns>The asynchronous task whose result contains the status</returns>
    /// <exception cref="DolibarrApiException">
    /// The call failed; <see cref="DolibarrApiException.Reason"/> distinguishes a timeout, a
    /// connection failure, an authentication rejection (401/403), a missing endpoint (404) and any
    /// other non-success response. Every failure is logged, with the endpoint, through
    /// <see cref="Nop.Services.Logging.ILogger"/> before this is thrown - the API token never appears
    /// in the log entry or in this exception's message
    /// </exception>
    public async Task<StatusResponse> GetStatusAsync()
    {
        await LogRequestAsync(DolibarrIntegrationDefaults.StatusPath, details: null);
        var stopwatch = Stopwatch.StartNew();

        HttpResponseMessage httpResponse;
        try
        {
            httpResponse = await _httpClient.GetAsync(DolibarrIntegrationDefaults.StatusPath);
        }
        catch (Exception exception) when (exception is OperationCanceledException or HttpRequestException)
        {
            var reason = exception is OperationCanceledException
                ? DolibarrApiFailureReason.Timeout
                : DolibarrApiFailureReason.ConnectionFailure;

            await LogStatusFailureAsync(reason, statusCode: null, exception);
            throw new DolibarrApiException(reason, exception);
        }

        var responseString = await httpResponse.Content.ReadAsStringAsync();

        if (!httpResponse.IsSuccessStatusCode)
        {
            var apiException = new DolibarrApiException(httpResponse.StatusCode, responseString);
            await LogStatusFailureAsync(apiException.Reason, httpResponse.StatusCode, exception: null);
            throw apiException;
        }

        try
        {
            var status = JsonConvert.DeserializeObject<StatusResponse>(responseString ?? string.Empty);

            await LogSuccessAsync(DolibarrIntegrationDefaults.StatusPath, httpResponse.StatusCode, stopwatch.Elapsed,
                $"dolibarrVersion={status?.DolibarrVersion}, moduleVersion={status?.ModuleVersion}, " +
                $"webshopWarehouseId={status?.WebshopWarehouseId}, pendingTransfers={status?.PendingTransfers}");

            return status;
        }
        catch (JsonException exception)
        {
            //a 200 from something other than the Dolibarr module (e.g. a misconfigured URL landing on a
            //login page or a reverse-proxy default page) - not a transport failure, but still not usable
            var apiException = new DolibarrApiException(httpResponse.StatusCode, responseString);
            await LogStatusFailureAsync(apiException.Reason, httpResponse.StatusCode, exception);
            throw apiException;
        }
    }

    //the three methods below belong to the inbound pull flow (Dolibarr -> nopCommerce, see SyncProductsTask):
    //deferred and not called by anything in this repository yet. Kept because the Dolibarr module
    //already implements these endpoints; remove this note once the pull flow is wired up.

    /// <summary>
    /// Get the list of pending stock transfers pushed in by Dolibarr
    /// </summary>
    /// <param name="limit">Maximum number of transfers to return</param>
    /// <param name="warehouseId">Source warehouse id to filter by, or 0 for all warehouses</param>
    /// <param name="includeFailed">Whether to include previously failed transfers</param>
    /// <returns>The asynchronous task whose result contains the pending transfers</returns>
    public async Task<TransfersPendingResponse> GetPendingTransfersAsync(int limit = 50, int warehouseId = 0, bool includeFailed = true)
    {
        var requestPath = QueryHelpers.AddQueryString(DolibarrIntegrationDefaults.PendingTransfersPath, new Dictionary<string, string>
        {
            ["limit"] = limit.ToString(),
            ["warehouse_id"] = warehouseId.ToString(),
            ["include_failed"] = includeFailed ? "1" : "0"
        });

        var responseString = await SendLoggedAsync(DolibarrIntegrationDefaults.PendingTransfersPath,
            $"limit={limit}, warehouseId={warehouseId}, includeFailed={includeFailed}", () => _httpClient.GetAsync(requestPath));

        var response = JsonConvert.DeserializeObject<TransfersPendingResponse>(responseString ?? string.Empty);
        await _logger.InformationAsync(
            $"Dolibarr pending transfers received: count={response?.Count}, " +
            $"transfers=[{string.Join(", ", response?.Transfers?.Select(transfer => $"transferId={transfer.TransferId} ref={transfer.Ref} lines={transfer.Lines?.Count}") ?? [])}]");

        return response;
    }

    /// <summary>
    /// Get a single stock transfer
    /// </summary>
    /// <param name="transferId">Transfer id</param>
    /// <returns>The asynchronous task whose result contains the transfer</returns>
    public async Task<Transfer> GetTransferAsync(int transferId)
    {
        var transferPath = DolibarrIntegrationDefaults.TransferPath(transferId);

        var responseString = await SendLoggedAsync(transferPath, $"transferId={transferId}", () => _httpClient.GetAsync(transferPath));

        var transfer = JsonConvert.DeserializeObject<Transfer>(responseString ?? string.Empty);
        await _logger.InformationAsync(
            $"Dolibarr transfer received: transferId={transfer?.TransferId}, ref={transfer?.Ref}, status={transfer?.Status}, lines={transfer?.Lines?.Count}");

        return transfer;
    }

    /// <summary>
    /// Acknowledge a stock transfer
    /// </summary>
    /// <param name="transferId">Transfer id</param>
    /// <param name="request">Acknowledgement request</param>
    /// <returns>The asynchronous task whose result contains the acknowledgement response</returns>
    public async Task<TransferAckResponse> AckTransferAsync(int transferId, TransferAckRequest request)
    {
        var requestContent = new StringContent(JsonConvert.SerializeObject(request), Encoding.UTF8, MimeTypes.ApplicationJson);
        var ackPath = DolibarrIntegrationDefaults.TransferAckPath(transferId);

        //the pull token is deliberately left out of the log entry, like the API token
        var responseString = await SendLoggedAsync(ackPath,
            $"transferId={transferId}, success={request?.Success}, lines={request?.Lines?.Count}, error={request?.Error}",
            () => _httpClient.PostAsync(ackPath, requestContent));

        var response = JsonConvert.DeserializeObject<TransferAckResponse>(responseString ?? string.Empty);
        await _logger.InformationAsync(
            $"Dolibarr transfer acknowledged: transferId={response?.TransferId}, status={response?.Status}, " +
            $"syncFlag={response?.SyncFlag}, alreadySynced={response?.AlreadySynced}, message={response?.Message}");

        return response;
    }

    //the live outbound push: called from EventConsumer on every paid order

    /// <summary>
    /// Notify Dolibarr that an order was completed (paid)
    /// </summary>
    /// <param name="request">The order and its sold product lines</param>
    /// <returns>The asynchronous task whose result contains the response</returns>
    /// <exception cref="DolibarrApiException">
    /// The call failed; <see cref="DolibarrApiException.Reason"/> distinguishes a timeout, a
    /// connection failure, an authentication rejection (401/403), a missing endpoint (404) and any
    /// other non-success response. Every failure is logged, with the order, its lines and the
    /// endpoint, through <see cref="Nop.Services.Logging.ILogger"/> before this is thrown - the API
    /// token never appears in the log entry or in this exception's message
    /// </exception>
    public async Task<OrderCompletedResponse> NotifyOrderCompletedAsync(OrderCompletedRequest request)
    {
        var requestContent = new StringContent(JsonConvert.SerializeObject(request), Encoding.UTF8, MimeTypes.ApplicationJson);

        await LogRequestAsync(DolibarrIntegrationDefaults.OrderCompletedPath, $"orderId={request.OrderId}, items=[{DescribeItems(request)}]");
        var stopwatch = Stopwatch.StartNew();

        HttpResponseMessage httpResponse;
        try
        {
            httpResponse = await _httpClient.PostAsync(DolibarrIntegrationDefaults.OrderCompletedPath, requestContent);
        }
        catch (Exception exception) when (exception is OperationCanceledException or HttpRequestException)
        {
            //no external cancellation token is ever passed here, so any OperationCanceledException
            //(TaskCanceledException is one) can only be the HttpClient.Timeout elapsing; anything else
            //that can't reach the endpoint at all (DNS, refused connection, TLS failure) is HttpRequestException.
            //Neither carries a response. Any other exception (e.g. a misconfigured client) is a bug, not a
            //transport failure, and is left to propagate rather than being mislabeled as one
            var reason = exception is OperationCanceledException
                ? DolibarrApiFailureReason.Timeout
                : DolibarrApiFailureReason.ConnectionFailure;

            await LogFailureAsync(reason, request, statusCode: null, exception);
            throw new DolibarrApiException(reason, exception);
        }

        var responseString = await httpResponse.Content.ReadAsStringAsync();

        if (!httpResponse.IsSuccessStatusCode)
        {
            var apiException = new DolibarrApiException(httpResponse.StatusCode, responseString);
            await LogFailureAsync(apiException.Reason, request, httpResponse.StatusCode, exception: null);
            throw apiException;
        }

        var response = JsonConvert.DeserializeObject<OrderCompletedResponse>(responseString ?? string.Empty);

        await LogSuccessAsync(DolibarrIntegrationDefaults.OrderCompletedPath, httpResponse.StatusCode, stopwatch.Elapsed,
            $"orderId={request.OrderId}, alreadyCompleted={response?.AlreadyCompleted}, " +
            $"movements=[{string.Join(", ", response?.Items?.Select(item => $"productId={item.FkProduct} movementId={item.StockMovementId} stock={item.StockReel}") ?? [])}]");

        if (response is null)
        {
            //a 2xx with an empty or "null" body still counts as delivered, but Dolibarr's confirmation of what it did is missing
            await _logger.WarningAsync(
                $"Dolibarr API response has no usable body: endpoint={DolibarrIntegrationDefaults.OrderCompletedPath}, orderId={request.OrderId}");
        }

        return response;
    }

    /// <summary>
    /// Notify Dolibarr of a compensating movement reversing a previously completed order: a
    /// cancellation, a full refund, or an accepted return
    /// </summary>
    /// <param name="request">The order, the reversal id and the items and quantities to reverse</param>
    /// <returns>The asynchronous task whose result contains the response</returns>
    /// <exception cref="DolibarrApiException">
    /// The call failed; <see cref="DolibarrApiException.Reason"/> distinguishes a timeout, a
    /// connection failure, an authentication rejection (401/403), a missing endpoint (404) and any
    /// other non-success response. Every failure is logged, with the order, its lines and the
    /// endpoint, through <see cref="Nop.Services.Logging.ILogger"/> before this is thrown - the API
    /// token never appears in the log entry or in this exception's message
    /// </exception>
    public async Task<OrderReversalResponse> NotifyOrderReversalAsync(OrderReversalRequest request)
    {
        var requestContent = new StringContent(JsonConvert.SerializeObject(request), Encoding.UTF8, MimeTypes.ApplicationJson);

        await LogRequestAsync(DolibarrIntegrationDefaults.OrderReversalPath,
            $"orderId={request.OrderId}, reversalId={request.ReversalId}, items=[{DescribeItems(request)}]");
        var stopwatch = Stopwatch.StartNew();

        HttpResponseMessage httpResponse;
        try
        {
            httpResponse = await _httpClient.PostAsync(DolibarrIntegrationDefaults.OrderReversalPath, requestContent);
        }
        catch (Exception exception) when (exception is OperationCanceledException or HttpRequestException)
        {
            var reason = exception is OperationCanceledException
                ? DolibarrApiFailureReason.Timeout
                : DolibarrApiFailureReason.ConnectionFailure;

            await LogFailureAsync(reason, request, statusCode: null, exception);
            throw new DolibarrApiException(reason, exception);
        }

        var responseString = await httpResponse.Content.ReadAsStringAsync();

        if (!httpResponse.IsSuccessStatusCode)
        {
            var apiException = new DolibarrApiException(httpResponse.StatusCode, responseString);
            await LogFailureAsync(apiException.Reason, request, httpResponse.StatusCode, exception: null);
            throw apiException;
        }

        var response = JsonConvert.DeserializeObject<OrderReversalResponse>(responseString ?? string.Empty);

        await LogSuccessAsync(DolibarrIntegrationDefaults.OrderReversalPath, httpResponse.StatusCode, stopwatch.Elapsed,
            $"orderId={request.OrderId}, reversalId={request.ReversalId}, alreadyReversed={response?.AlreadyReversed}, " +
            $"movements=[{string.Join(", ", response?.Items?.Select(item => $"productId={item.FkProduct} movementId={item.StockMovementId} stock={item.StockInWebshopWarehouse}") ?? [])}]");

        if (response is null)
        {
            await _logger.WarningAsync(
                $"Dolibarr API response has no usable body: endpoint={DolibarrIntegrationDefaults.OrderReversalPath}, orderId={request.OrderId}, reversalId={request.ReversalId}");
        }

        return response;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Describe the Dolibarr host the client talks to, for log entries, see <see cref="DescribeBaseUrl"/>
    /// </summary>
    private string DescribeTarget()
    {
        return _httpClient.BaseAddress is null ? "n/a" : DescribeBaseUrl(_httpClient.BaseAddress.AbsoluteUri);
    }

    private static string DescribeStatus(HttpStatusCode? statusCode)
    {
        return statusCode.HasValue ? $"{(int)statusCode.Value} ({statusCode.Value})" : "n/a";
    }

    private static string DescribeItems(OrderCompletedRequest request)
    {
        return string.Join(", ", request.Items.Select(item => string.IsNullOrEmpty(item.Attribute)
            ? $"productId={item.ProductId} qty={item.Quantity}"
            : $"productId={item.ProductId} qty={item.Quantity} {item.Attribute}={item.AttributeValue}"));
    }

    private static string DescribeItems(OrderReversalRequest request)
    {
        return string.Join(", ", request.Items.Select(item => $"productId={item.ProductId} qty={item.Quantity}"));
    }

    /// <summary>
    /// Log that a call to the Dolibarr API is about to be sent. Never logs the API token: it is only ever
    /// held in a request header, which this never touches
    /// </summary>
    private async Task LogRequestAsync(string endpoint, string details)
    {
        await _logger.InformationAsync(
            $"Dolibarr API call started: endpoint={endpoint}, target={DescribeTarget()}" + (details is null ? string.Empty : $", {details}"));
    }

    /// <summary>
    /// Log that a call to the Dolibarr API succeeded, with the status, how long it took and what Dolibarr answered
    /// </summary>
    private async Task LogSuccessAsync(string endpoint, HttpStatusCode statusCode, TimeSpan elapsed, string details)
    {
        await _logger.InformationAsync(
            $"Dolibarr API call succeeded: endpoint={endpoint}, target={DescribeTarget()}, status={DescribeStatus(statusCode)}, " +
            $"elapsedMs={(long)elapsed.TotalMilliseconds}, {details}");
    }

    /// <summary>
    /// Send a call of the inbound pull flow, logging the request and its outcome, and return the response
    /// body. A non-success status is logged and then thrown exactly as <see cref="HttpResponseMessage.EnsureSuccessStatusCode"/> does
    /// </summary>
    private async Task<string> SendLoggedAsync(string endpoint, string details, Func<Task<HttpResponseMessage>> send)
    {
        await LogRequestAsync(endpoint, details);
        var stopwatch = Stopwatch.StartNew();

        HttpResponseMessage httpResponse;
        try
        {
            httpResponse = await send();
        }
        catch (Exception exception) when (exception is OperationCanceledException or HttpRequestException)
        {
            await _logger.ErrorAsync(
                $"Dolibarr API call failed ({(exception is OperationCanceledException ? DolibarrApiFailureReason.Timeout : DolibarrApiFailureReason.ConnectionFailure)}): " +
                $"endpoint={endpoint}, target={DescribeTarget()}, {details}, status=n/a", exception);
            throw;
        }

        if (!httpResponse.IsSuccessStatusCode)
        {
            await _logger.ErrorAsync(
                $"Dolibarr API call failed ({DolibarrApiFailureReason.RequestFailed}): endpoint={endpoint}, target={DescribeTarget()}, " +
                $"{details}, status={DescribeStatus(httpResponse.StatusCode)}");
            httpResponse.EnsureSuccessStatusCode();
        }

        await _logger.InformationAsync(
            $"Dolibarr API call succeeded: endpoint={endpoint}, target={DescribeTarget()}, status={DescribeStatus(httpResponse.StatusCode)}, " +
            $"elapsedMs={(long)stopwatch.Elapsed.TotalMilliseconds}");

        return await httpResponse.Content.ReadAsStringAsync();
    }

    /// <summary>
    /// Log a failed status call - just the endpoint and the outcome, since the call carries no request
    /// body. Never logs the API token: it is only ever held in a request header, which this never touches
    /// </summary>
    private async Task LogStatusFailureAsync(DolibarrApiFailureReason reason, HttpStatusCode? statusCode, Exception exception)
    {
        await _logger.ErrorAsync(
            $"Dolibarr API call failed ({reason}): endpoint={DolibarrIntegrationDefaults.StatusPath}, target={DescribeTarget()}, " +
            $"status={DescribeStatus(statusCode)}",
            exception);
    }

    /// <summary>
    /// Log a failed order-completed call with enough context to diagnose it without reproducing it -
    /// the order, its lines, the endpoint and the outcome. Never logs the API token: it is only ever
    /// held in a request header, which this never touches
    /// </summary>
    private async Task LogFailureAsync(DolibarrApiFailureReason reason, OrderCompletedRequest request,
        HttpStatusCode? statusCode, Exception exception)
    {
        await _logger.ErrorAsync(
            $"Dolibarr API call failed ({reason}): endpoint={DolibarrIntegrationDefaults.OrderCompletedPath}, target={DescribeTarget()}, " +
            $"orderId={request.OrderId}, items=[{DescribeItems(request)}], status={DescribeStatus(statusCode)}",
            exception);
    }

    /// <summary>
    /// Log a failed order-reversal call with enough context to diagnose it without reproducing it -
    /// the order, the reversal id, its lines, the endpoint and the outcome. Never logs the API token
    /// </summary>
    private async Task LogFailureAsync(DolibarrApiFailureReason reason, OrderReversalRequest request,
        HttpStatusCode? statusCode, Exception exception)
    {
        await _logger.ErrorAsync(
            $"Dolibarr API call failed ({reason}): endpoint={DolibarrIntegrationDefaults.OrderReversalPath}, target={DescribeTarget()}, " +
            $"orderId={request.OrderId}, reversalId={request.ReversalId}, items=[{DescribeItems(request)}], status={DescribeStatus(statusCode)}",
            exception);
    }

    #endregion
}
