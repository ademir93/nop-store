using System.Net;
using Nop.Core;

namespace Nop.Plugin.Misc.DolibarrIntegration.Exceptions;

/// <summary>
/// Represents an error response from the Dolibarr API. <see cref="StatusCode"/> distinguishes a
/// rejected request (400), a missing resource (404), a conflict (409) and any other failure -
/// callers that need to react differently per outcome branch on it rather than catching a subtype
/// </summary>
public class DolibarrApiException : NopException
{
    //cap what lands in the log table (via NopException.Message) - a reverse proxy or WAF error page
    //returned on a real outage can be arbitrarily large; the full body is still on ResponseBody
    private const int MaxMessageBodyLength = 500;

    public DolibarrApiException(HttpStatusCode statusCode, string responseBody)
        : base($"Dolibarr API request failed with status {(int)statusCode} ({statusCode}): {Truncate(responseBody)}")
    {
        StatusCode = statusCode;
        ResponseBody = responseBody;
    }

    /// <summary>
    /// Gets the HTTP status code returned by the Dolibarr API
    /// </summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>
    /// Gets the raw response body returned by the Dolibarr API
    /// </summary>
    public string ResponseBody { get; }

    private static string Truncate(string responseBody)
    {
        if (string.IsNullOrEmpty(responseBody) || responseBody.Length <= MaxMessageBodyLength)
            return responseBody;

        return responseBody[..MaxMessageBodyLength] + "…";
    }
}
