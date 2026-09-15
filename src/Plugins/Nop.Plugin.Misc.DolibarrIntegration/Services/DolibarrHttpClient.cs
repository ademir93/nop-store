using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using Newtonsoft.Json;
using Nop.Core;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Status;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;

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
        var baseUrl = dolibarrIntegrationSettings.Url ?? string.Empty;
        if (!baseUrl.EndsWith('/'))
            baseUrl += "/";

        httpClient.BaseAddress = new Uri(baseUrl);
        httpClient.DefaultRequestHeaders.Add(HeaderNames.Accept, MimeTypes.ApplicationJson);
        httpClient.DefaultRequestHeaders.Add(DolibarrIntegrationDefaults.ApiKeyHeader, dolibarrIntegrationSettings.Token);

        _httpClient = httpClient;
    }

    #endregion

    #region Methods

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

    /// <summary>
    /// Notify Dolibarr that an order was completed (paid)
    /// </summary>
    /// <param name="lines">Sold product lines</param>
    /// <returns>The asynchronous task</returns>
    public async Task NotifyOrderCompletedAsync(IList<OrderProductLine> lines)
    {
        var requestContent = new StringContent(JsonConvert.SerializeObject(lines), Encoding.UTF8, MimeTypes.ApplicationJson);

        var httpResponse = await _httpClient.PostAsync(DolibarrIntegrationDefaults.OrderCompletedPath, requestContent);
        httpResponse.EnsureSuccessStatusCode();
    }

    #endregion
}
