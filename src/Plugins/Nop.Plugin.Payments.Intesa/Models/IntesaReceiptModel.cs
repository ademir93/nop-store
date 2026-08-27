using Nop.Web.Framework.Models;

namespace Nop.Plugin.Payments.Intesa.Models;

/// <summary>
/// Represents the post-payment receipt page model (the bank's transaction result)
/// </summary>
public record IntesaReceiptModel : BaseNopModel
{
    /// <summary>
    /// Gets or sets the order identifier shown to the customer (the custom order number / "oid")
    /// </summary>
    public string OrderId { get; set; }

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
    /// Gets or sets the gateway error message shown when the payment failed
    /// </summary>
    public string ErrorMessage { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the order is paid
    /// </summary>
    public bool Paid { get; set; }

    /// <summary>
    /// Gets or sets the internal order identifier used to build the order-details link
    /// </summary>
    public int OrderDetailsId { get; set; }

    /// <summary>
    /// Gets or sets the seller (merchant legal entity) name
    /// </summary>
    public string SellerName { get; set; }

    /// <summary>
    /// Gets or sets the seller address
    /// </summary>
    public string SellerAddress { get; set; }

    /// <summary>
    /// Gets or sets the seller phone number
    /// </summary>
    public string SellerPhone { get; set; }

    /// <summary>
    /// Gets or sets the seller email
    /// </summary>
    public string SellerEmail { get; set; }

    /// <summary>
    /// Gets or sets the seller tax identification number (PIB)
    /// </summary>
    public string SellerPib { get; set; }

    /// <summary>
    /// Gets or sets the seller company registration number (matični broj)
    /// </summary>
    public string SellerRegistrationNumber { get; set; }

    /// <summary>
    /// Gets or sets the customer full name (from the order billing address)
    /// </summary>
    public string CustomerName { get; set; }

    /// <summary>
    /// Gets or sets the customer email (from the order billing address)
    /// </summary>
    public string CustomerEmail { get; set; }

    /// <summary>
    /// Gets or sets the customer phone number (from the order billing address)
    /// </summary>
    public string CustomerPhone { get; set; }

    /// <summary>
    /// Gets or sets the customer one-line billing address
    /// </summary>
    public string CustomerAddress { get; set; }
}
