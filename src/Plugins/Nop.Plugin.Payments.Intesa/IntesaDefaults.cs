namespace Nop.Plugin.Payments.Intesa;

/// <summary>
/// Represents plugin constants
/// </summary>
public static class IntesaDefaults
{
    /// <summary>
    /// Gets the plugin system name
    /// </summary>
    public const string SystemName = "Payments.Intesa";

    /// <summary>
    /// Gets the locale resources prefix (every resource key registered by this plugin starts with it)
    /// </summary>
    public const string LocaleResourcesPrefix = "Plugins.Payments.Intesa";

    /// <summary>
    /// Gets the system name of the "transaction status changed" customer message template
    /// </summary>
    public const string TransactionStatusChangedCustomerNotification = "Payments.Intesa.TransactionStatusChanged.CustomerNotification";

    /// <summary>
    /// Gets the configuration route name
    /// </summary>
    public const string ConfigurationRouteName = "Plugin.Payments.Intesa.Configure";

    /// <summary>
    /// Gets the redirect (to the bank-hosted page) route name
    /// </summary>
    public const string RedirectRouteName = "Plugin.Payments.Intesa.Redirect";

    /// <summary>
    /// Gets the success callback (okUrl) route name
    /// </summary>
    public const string SuccessRouteName = "Plugin.Payments.Intesa.Success";

    /// <summary>
    /// Gets the failure callback (failUrl) route name
    /// </summary>
    public const string FailRouteName = "Plugin.Payments.Intesa.Fail";

    /// <summary>
    /// Gets the relative path of the redirect action (appended to the store location)
    /// </summary>
    public const string RedirectPath = "Plugins/Intesa/Redirect";

    /// <summary>
    /// Gets the relative path of the success callback (appended to the store location)
    /// </summary>
    public const string SuccessPath = "Plugins/Intesa/Success";

    /// <summary>
    /// Gets the relative path of the failure callback (appended to the store location)
    /// </summary>
    public const string FailPath = "Plugins/Intesa/Fail";

    /// <summary>
    /// Gets the post-payment landing route name (session-independent interstitial)
    /// </summary>
    public const string LandingRouteName = "Plugin.Payments.Intesa.Landing";

    /// <summary>
    /// Gets the relative path of the post-payment landing action (appended to the store location)
    /// </summary>
    public const string LandingPath = "Plugins/Intesa/Landing";

    /// <summary>
    /// Gets the post-payment receipt route name (session-independent, keyed by the order GUID;
    /// the landing interstitial forwards here)
    /// </summary>
    public const string ReceiptRouteName = "Plugin.Payments.Intesa.Receipt";

    /// <summary>
    /// Gets the relative path of the post-payment receipt action (appended to the store location)
    /// </summary>
    public const string ReceiptPath = "Plugins/Intesa/Receipt";

    /// <summary>
    /// Gets the generic attribute key prefix for a single redirect attempt: each attempt is stored
    /// under its own key ("Payments.Intesa.Attempt.{rnd}", value "{amount}:{currency}") so that
    /// concurrent redirects never contend on a shared list (no read-modify-write, no lost update)
    /// </summary>
    public const string AttemptAttributeNamePrefix = "Payments.Intesa.Attempt.";

    /// <summary>
    /// Gets the HttpContext.Items key set before the core MarkOrderAsPaidAsync call to tell other
    /// plugins not to auto-create shipments during the payment callback. Nop.Plugin.Shipping.Dexpress
    /// reads this same literal key (it declares its own copy of the constant - there is deliberately
    /// no project reference between the plugins), so the two literals must stay in sync.
    /// </summary>
    public const string SuppressAutoShipmentCreationKey = "Nop.SuppressAutoShipmentCreation";

    /// <summary>
    /// Gets the generic attribute key (stored against the Store entity) holding the company tax
    /// identification number (PIB) edited on the admin store details page
    /// </summary>
    public const string CompanyPibAttribute = "CompanyPib";

    /// <summary>
    /// Gets the generic attribute key (stored against the Store entity) holding the company
    /// registration number (matični broj) edited on the admin store details page
    /// </summary>
    public const string CompanyRegistrationNumberAttribute = "CompanyRegistrationNumber";

    /// <summary>
    /// NestPay wire-level field names (request and response)
    /// </summary>
    public static class Fields
    {
        public const string ClientId = "clientid";
        public const string StoreType = "storetype";
        public const string TranType = "trantype";
        public const string Amount = "amount";
        public const string Currency = "currency";
        public const string Oid = "oid";
        public const string OkUrl = "okUrl";
        public const string FailUrl = "failUrl";
        public const string Language = "lang";
        public const string Rnd = "rnd";
        public const string Hash = "hash";
        public const string HashAlgorithm = "hashAlgorithm";
        public const string Encoding = "encoding";
        public const string RefreshTime = "refreshtime";
        public const string Instalment = "instalment";
        public const string Email = "email";
        public const string Tel = "tel";
        public const string BillToName = "BillToName";
        public const string BillToCompany = "BillToCompany";
        public const string BillToStreet1 = "BillToStreet1";
        public const string BillToCity = "BillToCity";
        public const string BillToStateProv = "BillToStateProv";
        public const string BillToPostalCode = "BillToPostalCode";
        public const string BillToCountry = "BillToCountry";
        public const string ShipToName = "ShipToName";
        public const string ShipToStreet1 = "ShipToStreet1";
        public const string ShipToStreet2 = "ShipToStreet2";
        public const string ShipToCity = "ShipToCity";
        public const string ShipToStateProv = "ShipToStateProv";
        public const string ShipToPostalCode = "ShipToPostalCode";
        public const string ShopUrl = "shopurl";

        public const string Response = "Response";
        public const string ProcReturnCode = "ProcReturnCode";
        public const string AuthCode = "AuthCode";
        public const string HostRefNum = "HostRefNum";
        public const string TransId = "TransId";
        public const string ErrMsg = "ErrMsg";
        public const string ReturnOid = "ReturnOid";
        public const string MaskedPan = "MaskedPan";
        public const string MdStatus = "mdStatus";
        public const string MdErrorMsg = "mdErrorMsg";
        public const string CardBrand = "EXTRA.CARDBRAND";
        public const string TrxDate = "EXTRA.TRXDATE"; //the bank's transaction timestamp
        public const string HashParams = "HASHPARAMS";
        public const string HashParamsVal = "HASHPARAMSVAL";
        public const string ResponseHash = "HASH";
    }

    /// <summary>
    /// Supported "hashAlgorithm" values
    /// </summary>
    public static class HashAlgorithms
    {
        public const string Ver2 = "ver2";
        public const string Ver3 = "ver3";
    }

    /// <summary>
    /// Supported "trantype" values
    /// </summary>
    public static class TransactionTypes
    {
        public const string Auth = "Auth";
        public const string PreAuth = "PreAuth";
    }

    /// <summary>
    /// Supported "lang" values (the hosted payment page languages offered by the gateway)
    /// </summary>
    public static class Languages
    {
        public const string Serbian = "sr";
        public const string English = "en";
    }
}
