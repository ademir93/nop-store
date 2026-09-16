using System.Net;
using Nop.Core;

namespace Nop.Plugin.Misc.DolibarrIntegration.Exceptions;

/// <summary>
/// Represents a failed outbound call to the Dolibarr API. <see cref="Reason"/> distinguishes a
/// timeout, a connection failure, an authentication rejection (401/403), a missing endpoint (404)
/// and any other non-success response - callers that need to react differently per outcome branch
/// on it rather than catching a subtype. <see cref="StatusCode"/> is only set when a response was
/// actually received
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
        Reason = ClassifyStatusCode(statusCode);
    }

    public DolibarrApiException(DolibarrApiFailureReason reason, Exception innerException)
        : base($"Dolibarr API request failed ({reason})", innerException)
    {
        Reason = reason;
    }

    /// <summary>
    /// Gets the HTTP status code returned by the Dolibarr API, or null when no response was received
    /// (<see cref="DolibarrApiFailureReason.Timeout"/> or <see cref="DolibarrApiFailureReason.ConnectionFailure"/>)
    /// </summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>
    /// Gets the raw response body returned by the Dolibarr API, or null when no response was received
    /// </summary>
    public string ResponseBody { get; }

    /// <summary>
    /// Gets the reason this call failed
    /// </summary>
    public DolibarrApiFailureReason Reason { get; }

    private static DolibarrApiFailureReason ClassifyStatusCode(HttpStatusCode statusCode) => statusCode switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => DolibarrApiFailureReason.AuthenticationRejected,
        HttpStatusCode.NotFound => DolibarrApiFailureReason.EndpointNotFound,
        _ => DolibarrApiFailureReason.RequestFailed
    };

    private static string Truncate(string responseBody)
    {
        if (string.IsNullOrEmpty(responseBody) || responseBody.Length <= MaxMessageBodyLength)
            return responseBody;

        return responseBody[..MaxMessageBodyLength] + "…";
    }
}
