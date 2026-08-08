using Nop.Core.Configuration;

namespace Nop.Plugin.Payments.Intesa;

/// <summary>
/// Represents settings of the Banca Intesa (NestPay 3D Pay Hosting) payment plugin
/// </summary>
public class IntesaPaymentSettings : ISettings
{
    /// <summary>
    /// Gets or sets the merchant identifier ("clientid") issued by the bank
    /// </summary>
    public string ClientId { get; set; }

    /// <summary>
    /// Gets or sets the secret store key used for request/response hashing
    /// </summary>
    public string StoreKey { get; set; }

    /// <summary>
    /// Gets or sets the gateway URL (".../fim/est3dgate"; test and production hosts differ)
    /// </summary>
    public string GatewayUrl { get; set; }

    /// <summary>
    /// Gets or sets the transaction type ("Auth" or "PreAuth")
    /// </summary>
    public string TransactionType { get; set; }

    /// <summary>
    /// Gets or sets the hash version ("ver2" or "ver3")
    /// </summary>
    public string HashAlgorithm { get; set; }

    /// <summary>
    /// Gets or sets the hosted payment page language (e.g. "en", "sr", "tr")
    /// </summary>
    public string Language { get; set; }

    /// <summary>
    /// Gets or sets the store type; "3d_pay_hosting" for the fully hosted page
    /// </summary>
    public string StoreType { get; set; }

    /// <summary>
    /// Gets or sets the ISO 4217 code of the currency the merchant account at the bank is
    /// denominated in - either the alphabetic form (e.g. "RSD") or the numeric form (e.g. "941").
    /// Leave blank to charge in the primary store currency; when the resolved currency differs
    /// from the primary store currency, the order total is converted into it (it must then be a
    /// published store currency)
    /// </summary>
    public string CurrencyCode { get; set; }

    /// <summary>
    /// Gets or sets the number of seconds before the gateway result page auto-redirects back to the store
    /// </summary>
    public int RefreshTime { get; set; }

    /// <summary>
    /// Gets or sets the instalment count (blank = no instalments; note the single-l spelling on the wire)
    /// </summary>
    public string Instalment { get; set; }

    /// <summary>
    /// Gets or sets the URL of the "back to order" button on the bank-hosted page ("shopurl");
    /// blank means the store location is sent
    /// </summary>
    public string ShopUrl { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to pass billing and shipping info
    /// (name, address, email, phone) to the gateway
    /// </summary>
    public bool PassBillingInfo { get; set; }

    /// <summary>
    /// Gets or sets an additional fee
    /// </summary>
    public decimal AdditionalFee { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the additional fee is a percentage of the order total
    /// </summary>
    public bool AdditionalFeePercentage { get; set; }
}
