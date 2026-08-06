namespace Nop.Plugin.Shipping.Dexpress.Dtos;

/// <summary>
/// Represents the result of a Dexpress "data/checkaddress" request.
/// The API returns a plain (JSON-quoted) string: "TEST" for a test username,
/// "OK" for a production username, otherwise an error description.
/// This is not serialized to/from JSON - it is populated by the service.
/// </summary>
public class CheckAddressResponse
{
    /// <summary>
    /// True when the address was accepted by Dexpress (body was "OK" or "TEST").
    /// </summary>
    public bool IsValid { get; set; }

    /// <summary>
    /// The unquoted response value ("OK"/"TEST" on success, or the error description on failure).
    /// </summary>
    public string Message { get; set; }

    /// <summary>
    /// The raw response body string as received from Dexpress.
    /// </summary>
    public string RawResponse { get; set; }
}
