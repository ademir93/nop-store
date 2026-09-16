namespace Nop.Plugin.Misc.DolibarrIntegration.Exceptions;

/// <summary>
/// Represents the reason an outbound Dolibarr API call failed, distinguishing failures that never
/// received an HTTP response (timeout, connection failure) from ones that did (authentication
/// rejection, missing endpoint, any other non-success status)
/// </summary>
public enum DolibarrApiFailureReason
{
    /// <summary>
    /// The request exceeded the configured timeout before a response was received
    /// </summary>
    Timeout,

    /// <summary>
    /// The request could not reach the endpoint (DNS, refused connection, TLS failure, etc.)
    /// </summary>
    ConnectionFailure,

    /// <summary>
    /// The endpoint rejected the API token (401 or 403)
    /// </summary>
    AuthenticationRejected,

    /// <summary>
    /// The endpoint does not exist on the Dolibarr side (404)
    /// </summary>
    EndpointNotFound,

    /// <summary>
    /// Any other non-success response (400, 409, 500, etc.)
    /// </summary>
    RequestFailed
}
