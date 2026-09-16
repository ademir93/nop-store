using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using Newtonsoft.Json;
using Nop.Core;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Status;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;
using Nop.Plugin.Misc.DolibarrIntegration.Exceptions;

namespace Nop.Plugin.Misc.DolibarrIntegration.Services;

/// <summary>
/// Represents HTTP client to request the Dolibarr API
/// </summary>
public class DolibarrHttpClient
{
    #region Fields

    protected readonly HttpClient _httpClient;

    #endregion

    #region Ctor

    public DolibarrHttpClient(HttpClient httpClient, DolibarrIntegrationSettings dolibarrIntegrationSettings)
    {
        _httpClient = httpClient;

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

    //the four methods below belong to the inbound pull flow (Dolibarr -> nopCommerce, see SyncProductsTask):
    //deferred and not called by anything in this repository yet. Kept because the Dolibarr module
    //already implements these endpoints; remove this note once the pull flow is wired up.

    /// <summary>
    /// Get the Dolibarr connector status
    /// </summary>
    /// <returns>The asynchronous task whose result contains the status</returns>
    public async Task<StatusResponse> GetStatusAsync()
    {
        var httpResponse = await _httpClient.GetAsync(DolibarrIntegrationDefaults.StatusPath);
        httpResponse.EnsureSuccessStatusCode();

        var responseString = await httpResponse.Content.ReadAsStringAsync();

        return JsonConvert.DeserializeObject<StatusResponse>(responseString ?? string.Empty);
    }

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
    /// A non-success response; <see cref="DolibarrApiException.StatusCode"/> distinguishes a rejected
    /// request (400), a missing resource (404), a conflict (409) and any other failure
    /// </exception>
    public async Task<OrderCompletedResponse> NotifyOrderCompletedAsync(OrderCompletedRequest request)
    {
        var requestContent = new StringContent(JsonConvert.SerializeObject(request), Encoding.UTF8, MimeTypes.ApplicationJson);

        var httpResponse = await _httpClient.PostAsync(DolibarrIntegrationDefaults.OrderCompletedPath, requestContent);
        var responseString = await httpResponse.Content.ReadAsStringAsync();

        if (!httpResponse.IsSuccessStatusCode)
            throw new DolibarrApiException(httpResponse.StatusCode, responseString);

        return JsonConvert.DeserializeObject<OrderCompletedResponse>(responseString ?? string.Empty);
    }

    #endregion
}
