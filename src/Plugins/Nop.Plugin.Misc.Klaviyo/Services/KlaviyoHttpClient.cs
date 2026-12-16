using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Nop.Core.Domain.Logging;
using Nop.Services.Logging;

namespace Nop.Plugin.Misc.Klaviyo.Services;

/// <summary>
/// Represents the HTTP client for the Klaviyo server-side API.
/// Calls never throw: failures are logged and reported in the result, so a Klaviyo outage can't break checkout.
/// </summary>
public class KlaviyoHttpClient
{
    #region Fields

    private static readonly JsonSerializerSettings _jsonSettings = new()
    {
        NullValueHandling = NullValueHandling.Ignore,
        DateParseHandling = DateParseHandling.None
    };

    private readonly HttpClient _httpClient;
    private readonly ILogger _logger;
    private readonly KlaviyoSettings _settings;

    private bool _unavailable;

    #endregion

    #region Ctor

    public KlaviyoHttpClient(HttpClient httpClient, KlaviyoSettings settings, ILogger logger)
    {
        httpClient.BaseAddress = new Uri(KlaviyoDefaults.ApiBaseUrl);
        httpClient.Timeout = KlaviyoDefaults.RequestTimeout;
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(KlaviyoDefaults.UserAgent);
        httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(KlaviyoDefaults.JsonApiMediaType));
        httpClient.DefaultRequestHeaders.Add("revision", KlaviyoDefaults.ApiRevision);

        _httpClient = httpClient;
        _settings = settings;
        _logger = logger;
    }

    #endregion

    #region Utilities

    private async Task<KlaviyoResponse> SendAsync(HttpMethod method, string path, object body, string apiKey)
    {
        apiKey ??= _settings.PrivateApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            return KlaviyoResponse.Failed(0, "The Klaviyo private API key is not set");

        if (_unavailable)
            return KlaviyoResponse.Failed(0, "Klaviyo did not respond to an earlier call in this request");

        var json = body is null ? null : JsonConvert.SerializeObject(body, _jsonSettings);

        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Klaviyo-API-Key", apiKey.Trim());
            if (json is not null)
                request.Content = new StringContent(json, Encoding.UTF8, KlaviyoDefaults.JsonApiMediaType);

            HttpResponseMessage response;
            try
            {
                response = await _httpClient.SendAsync(request);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
                //a timeout is not retried: the customer is waiting on this request
                if (exception is HttpRequestException && attempt < KlaviyoDefaults.MaxRetries)
                {
                    await Delay(TimeSpan.FromSeconds(1 << attempt));
                    continue;
                }

                //skip the remaining calls of this request (e.g. one per order line) instead of waiting on each
                _unavailable = true;
                await _logger.WarningAsync($"{KlaviyoDefaults.SystemName}: {method} {path} failed: {exception.Message}", exception);

                return KlaviyoResponse.Failed(0, exception.Message);
            }

            using (response)
            {
                var content = await response.Content.ReadAsStringAsync();
                var status = (int)response.StatusCode;

                if (_settings.LogRequests)
                    await _logger.InsertLogAsync(LogLevel.Debug, $"{KlaviyoDefaults.SystemName}: {method} {path} -> {status}",
                        $"Request:{Environment.NewLine}{json}{Environment.NewLine}{Environment.NewLine}Response:{Environment.NewLine}{content}");

                if (response.IsSuccessStatusCode)
                    return KlaviyoResponse.Ok(status, content);

                var retryable = response.StatusCode == HttpStatusCode.TooManyRequests || status >= 500;
                if (retryable && attempt < KlaviyoDefaults.MaxRetries)
                {
                    await Delay(GetRetryDelay(response, attempt));
                    continue;
                }

                var error = ReadError(content) ?? response.ReasonPhrase;
                await _logger.WarningAsync($"{KlaviyoDefaults.SystemName}: {method} {path} returned {status}: {error}");

                return KlaviyoResponse.Failed(status, error);
            }
        }
    }

    private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
    {
        var delay = response.Headers.RetryAfter?.Delta
            ?? (response.Headers.TryGetValues("Retry-After", out var values) && int.TryParse(values.FirstOrDefault(), out var seconds)
                ? TimeSpan.FromSeconds(seconds)
                : TimeSpan.FromSeconds(1 << attempt));

        return delay > KlaviyoDefaults.MaxRetryDelay ? KlaviyoDefaults.MaxRetryDelay : delay;
    }

    /// <summary>
    /// Reads "title: detail" of the first error in a JSON:API error body
    /// </summary>
    internal static string ReadError(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;

        try
        {
            var error = JObject.Parse(content)["errors"]?.FirstOrDefault();
            if (error is null)
                return null;

            var title = error.Value<string>("title");
            var detail = error.Value<string>("detail");

            return string.IsNullOrEmpty(detail) ? title : $"{title}: {detail}";
        }
        catch (JsonException)
        {
            return null;
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Sends a POST request with a JSON:API body
    /// </summary>
    public Task<KlaviyoResponse> PostAsync(string path, object body)
    {
        return SendAsync(HttpMethod.Post, path, body, null);
    }

    /// <summary>
    /// Validates a private key and reads the account's public API key (site ID)
    /// </summary>
    /// <param name="privateApiKey">Key to check</param>
    /// <returns>The public key, or an error message</returns>
    public async Task<(string publicApiKey, string error)> GetPublicApiKeyAsync(string privateApiKey)
    {
        var response = await SendAsync(HttpMethod.Get, "accounts", null, privateApiKey);
        if (!response.Success)
            return (null, response.Error);

        var publicKey = JObject.Parse(response.Content)["data"]?.FirstOrDefault()?["attributes"]?.Value<string>("public_api_key");

        return string.IsNullOrEmpty(publicKey)
            ? (null, "The Klaviyo account response has no public API key")
            : (publicKey, null);
    }

    /// <summary>
    /// Gets all lists of the account
    /// </summary>
    /// <returns>Lists as (id, name), or an error message</returns>
    public async Task<(IList<(string id, string name)> lists, string error)> GetListsAsync()
    {
        var lists = new List<(string id, string name)>();
        var path = "lists?fields[list]=name";

        //cap the pages so a bad "next" link can't loop forever (page size is 10)
        for (var page = 0; page < 50 && !string.IsNullOrEmpty(path); page++)
        {
            var response = await SendAsync(HttpMethod.Get, path, null, null);
            if (!response.Success)
                return (lists, response.Error);

            var json = JObject.Parse(response.Content);
            foreach (var item in json["data"] ?? new JArray())
                lists.Add((item.Value<string>("id"), item["attributes"]?.Value<string>("name")));

            path = json["links"]?.Value<string>("next");
        }

        return (lists.OrderBy(list => list.name).ToList(), null);
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the delay function used between retries (replaced in tests)
    /// </summary>
    internal Func<TimeSpan, Task> Delay { get; set; } = Task.Delay;

    #endregion
}

/// <summary>
/// Represents the result of a Klaviyo request
/// </summary>
public record KlaviyoResponse(bool Success, int StatusCode, string Content, string Error)
{
    public static KlaviyoResponse Ok(int statusCode, string content) => new(true, statusCode, content, null);

    public static KlaviyoResponse Failed(int statusCode, string error) => new(false, statusCode, null, error);
}
