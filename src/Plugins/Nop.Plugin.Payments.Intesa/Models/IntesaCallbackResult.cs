using Nop.Core.Domain.Orders;

namespace Nop.Plugin.Payments.Intesa.Models;

/// <summary>
/// Represents the parsed and validated bank (okUrl/failUrl) callback
/// </summary>
public class IntesaCallbackResult
{
    /// <summary>
    /// Gets or sets a value indicating whether the payment succeeded (hash valid, approved, all cross-checks passed)
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the response hash validated against the store key
    /// </summary>
    public bool HashValid { get; set; }

    /// <summary>
    /// Gets or sets the matched nopCommerce order (null when the "oid" is unknown)
    /// </summary>
    public Order Order { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the order was already paid (replayed callback)
    /// </summary>
    public bool AlreadyPaid { get; set; }

    /// <summary>
    /// Gets or sets the gateway "Response" field (Approved / Declined / Error)
    /// </summary>
    public string Response { get; set; }

    /// <summary>
    /// Gets or sets the gateway "ProcReturnCode" field ("00" = authorized)
    /// </summary>
    public string ProcReturnCode { get; set; }

    /// <summary>
    /// Gets or sets the 3-D Secure "mdStatus" field
    /// </summary>
    public string MdStatus { get; set; }

    /// <summary>
    /// Gets or sets the authorization code
    /// </summary>
    public string AuthCode { get; set; }

    /// <summary>
    /// Gets or sets the NestPay transaction identifier
    /// </summary>
    public string TransId { get; set; }

    /// <summary>
    /// Gets or sets the host reference number
    /// </summary>
    public string HostRefNum { get; set; }

    /// <summary>
    /// Gets or sets the gateway transaction date (EXTRA.TRXDATE)
    /// </summary>
    public string TrxDate { get; set; }

    /// <summary>
    /// Gets or sets the error message (when declined/error)
    /// </summary>
    public string ErrMsg { get; set; }

    /// <summary>
    /// Gets or sets the MPI error message
    /// </summary>
    public string MdErrorMsg { get; set; }

    /// <summary>
    /// Gets or sets the echoed order identifier
    /// </summary>
    public string Oid { get; set; }

    /// <summary>
    /// Gets or sets the masked card number (e.g. 454360***7853)
    /// </summary>
    public string MaskedPan { get; set; }

    /// <summary>
    /// Gets or sets the card brand (EXTRA.CARDBRAND)
    /// </summary>
    public string CardBrand { get; set; }

    /// <summary>
    /// Gets or sets the echoed amount string
    /// </summary>
    public string Amount { get; set; }

    /// <summary>
    /// Gets or sets the echoed ISO numeric currency string
    /// </summary>
    public string Currency { get; set; }

    /// <summary>
    /// Gets or sets the echoed random nonce
    /// </summary>
    public string Rnd { get; set; }
}
