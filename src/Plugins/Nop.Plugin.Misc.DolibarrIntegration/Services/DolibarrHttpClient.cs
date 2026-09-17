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
            return JsonConvert.DeserializeObject<StatusResponse>(responseString ?? string.Empty);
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

        var httpResponse = await _httpClient.GetAsync(requestPath);
        httpResponse.EnsureSuccessStatusCode();

        var responseString = await httpResponse.Content.ReadAsStringAsync();

        return JsonConvert.DeserializeObject<TransfersPendingResponse>(responseString ?? string.Empty);
    }

    /// <summary>
    /// Get a single stock transfer
    /// </summary>
    /// <param name="transferId">Transfer id</param>
    /// <returns>The asynchronous task whose result contains the transfer</returns>
    public async Task<Transfer> GetTransferAsync(int transferId)
    {
        var httpResponse = await _httpClient.GetAsync(DolibarrIntegrationDefaults.TransferPath(transferId));
        httpResponse.EnsureSuccessStatusCode();

        var responseString = await httpResponse.Content.ReadAsStringAsync();

        return JsonConvert.DeserializeObject<Transfer>(responseString ?? string.Empty);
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

        var httpResponse = await _httpClient.PostAsync(DolibarrIntegrationDefaults.TransferAckPath(transferId), requestContent);
        httpResponse.EnsureSuccessStatusCode();

        var responseString = await httpResponse.Content.ReadAsStringAsync();

        return JsonConvert.DeserializeObject<TransferAckResponse>(responseString ?? string.Empty);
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

        return JsonConvert.DeserializeObject<OrderCompletedResponse>(responseString ?? string.Empty);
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

        return JsonConvert.DeserializeObject<OrderReversalResponse>(responseString ?? string.Empty);
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Log a failed status call - just the endpoint and the outcome, since the call carries no request
    /// body. Never logs the API token: it is only ever held in a request header, which this never touches
    /// </summary>
    private async Task LogStatusFailureAsync(DolibarrApiFailureReason reason, HttpStatusCode? statusCode, Exception exception)
    {
        var status = statusCode.HasValue ? $"{(int)statusCode.Value} ({statusCode.Value})" : "n/a";

        await _logger.ErrorAsync(
            $"Dolibarr API call failed ({reason}): endpoint={DolibarrIntegrationDefaults.StatusPath}, status={status}",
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
        var items = string.Join(", ", request.Items.Select(item => $"productId={item.ProductId} qty={item.Quantity}"));
        var status = statusCode.HasValue ? $"{(int)statusCode.Value} ({statusCode.Value})" : "n/a";

        await _logger.ErrorAsync(
            $"Dolibarr API call failed ({reason}): endpoint={DolibarrIntegrationDefaults.OrderCompletedPath}, " +
            $"orderId={request.OrderId}, items=[{items}], status={status}",
            exception);
    }

    /// <summary>
    /// Log a failed order-reversal call with enough context to diagnose it without reproducing it -
    /// the order, the reversal id, its lines, the endpoint and the outcome. Never logs the API token
    /// </summary>
    private async Task LogFailureAsync(DolibarrApiFailureReason reason, OrderReversalRequest request,
        HttpStatusCode? statusCode, Exception exception)
    {
        var items = string.Join(", ", request.Items.Select(item => $"productId={item.ProductId} qty={item.Quantity}"));
        var status = statusCode.HasValue ? $"{(int)statusCode.Value} ({statusCode.Value})" : "n/a";

        await _logger.ErrorAsync(
            $"Dolibarr API call failed ({reason}): endpoint={DolibarrIntegrationDefaults.OrderReversalPath}, " +
            $"orderId={request.OrderId}, reversalId={request.ReversalId}, items=[{items}], status={status}",
            exception);
    }

    #endregion
}
