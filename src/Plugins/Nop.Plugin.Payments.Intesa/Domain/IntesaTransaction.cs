using Nop.Core;

namespace Nop.Plugin.Payments.Intesa.Domain;

/// <summary>
/// Represents a single bank (okUrl/failUrl) callback recorded as a transaction row; every
/// authenticated attempt on an order is retained, successful or not
/// </summary>
public class IntesaTransaction : BaseEntity
{
    /// <summary>
    /// Gets or sets the identifier of the nopCommerce order the callback was matched to
    /// </summary>
    public int OrderId { get; set; }

    /// <summary>
    /// Gets or sets the echoed order identifier ("oid" - the custom order number sent to the bank)
    /// </summary>
    public string Oid { get; set; }

    /// <summary>
    /// Gets or sets the authorization code
    /// </summary>
    public string AuthCode { get; set; }

    /// <summary>
    /// Gets or sets the gateway "Response" field (Approved / Declined / Error)
    /// </summary>
    public string Response { get; set; }

    /// <summary>
    /// Gets or sets the gateway "ProcReturnCode" field ("00" = authorized)
    /// </summary>
    public string ProcReturnCode { get; set; }

    /// <summary>
    /// Gets or sets the gateway transaction date (EXTRA.TRXDATE)
    /// </summary>
    public string TrxDate { get; set; }

    /// <summary>
    /// Gets or sets the 3-D Secure "mdStatus" field
    /// </summary>
    public string MdStatus { get; set; }

    /// <summary>
    /// Gets or sets the NestPay transaction identifier
    /// </summary>
    public string TransId { get; set; }

    /// <summary>
    /// Gets or sets the host reference number
    /// </summary>
    public string HostRefNum { get; set; }

    /// <summary>
    /// Gets or sets the error message (when declined/error)
    /// </summary>
    public string ErrMsg { get; set; }

    /// <summary>
    /// Gets or sets the MPI error message
    /// </summary>
    public string MdErrorMsg { get; set; }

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
    /// Gets or sets a value indicating whether the payment succeeded (approved, authorized, 3-D Secure passed)
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// Gets or sets the date and time the callback was recorded (UTC)
    /// </summary>
    public DateTime CreatedOnUtc { get; set; }
}
