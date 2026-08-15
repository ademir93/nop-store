using Nop.Core;

namespace Nop.Plugin.Shipping.Dexpress;

public class DexpressDefaults
{
    public static string SystemName => "Shipping.Dexpress";
    
    public static string UserAgent => $"nopCommerce-{NopVersion.CURRENT_VERSION}";
    
    public static (string Name, string Type, int Period) SynchronizationTask =>
        ("Synchronization (Dexpress addresses)", "Nop.Plugin.Shipping.Dexpress.Services.DexpressSyncTask", 86400);

    /// <summary>
    /// Fallback package mass (in grams) used when a shipment weight cannot be computed.
    /// </summary>
    public const int DefaultMassGrams = 500;

    /// <summary>
    /// nopCommerce Country id of Serbia. Dexpress ships only within Serbia, so the address widget
    /// posts this fixed value (hidden input) while the core country select stays disabled/hidden.
    /// </summary>
    public const int SerbiaCountryId = 198;

    /// <summary>
    /// nopCommerce StateProvince id of the single Serbian state/province row, posted alongside
    /// <see cref="SerbiaCountryId"/> by the address widget.
    /// </summary>
    public const int SerbiaStateProvinceId = 1433;

    /// <summary>
    /// Default value for the AddShipment "ReturnDoc" flag (0 = no return document).
    /// </summary>
    public const int ReturnDoc = 0;

    /// <summary>
    /// Carrier (D Express) info line printed in the header of the shipping label.
    /// </summary>
    public const string CarrierInfo = "D Express doo, Zage Malivuk 1, Beograd";

    /// <summary>
    /// Relative path (inside Nop.Web) to the Unicode TTF used for the label so Serbian-Latin
    /// characters (Đ, ć, č ...) render. Loaded with BaseFont.IDENTITY_H and embedded.
    /// </summary>
    public const string LabelFontPath = "~/App_Data/Pdf/OpenSans.ttf";

    /// <summary>
    /// Name of the message template used to tell the customer that the D Express shipment status changed.
    /// Seeded on install; the store owner can freely edit its subject/body in the admin area.
    /// </summary>
    public const string SHIPMENT_STATUS_CHANGED_CUSTOMER_NOTIFICATION = "Shipping.Dexpress.ShipmentStatusChanged.CustomerNotification";

    /// <summary>
    /// Status codes that trigger a customer email out of the box. Deliberately a subset of the full
    /// status list - purely internal/logistical transitions would only confuse the customer, so only
    /// the codes the customer can act on (or genuinely cares about) are included.
    /// </summary>
    public const string DEFAULT_CUSTOMER_NOTIFY_STATUS_CODES = "-13,-12,-1,0,1,3,4,6,8,9,12,19,20,21,25,106,108,109,112,119,125,820,830,840,842";

    /// <summary>
    /// How old (in days) an unprocessed notify event may be and still be worth emailing about. Beyond
    /// this the status is stale news to the customer, so the reconciliation sweep retires the event
    /// instead of sending it.
    /// </summary>
    public const int NOTIFY_EVENT_RECONCILE_MAX_AGE_DAYS = 7;
}