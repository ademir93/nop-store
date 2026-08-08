using Nop.Core.Configuration;

namespace Nop.Plugin.Shipping.Dexpress;

public class DexpressSettings : ISettings
{
    public string CClientId { get; set; }
    public string Username { get; set; }

    public string Password { get; set; }

    public string ApiUrl { get; set; }

    public string Datetime { get; set; }
    
    public string Prefix { get; set; }
    
    public int RangeFrom { get; set; }

    public int RangeTo { get; set; }

    //sender / pickup details (used for both the client (C*) and pickup (Pu*) blocks of AddShipment)
    public string SenderName { get; set; }

    public string SenderAddress { get; set; }

    public string SenderAddressNum { get; set; }

    public int SenderTownId { get; set; }

    public string SenderContactName { get; set; }

    public string SenderContactPhone { get; set; }

    //shipment defaults
    public int DeliveryTypeId { get; set; }

    public int PaymentBy { get; set; }

    public int PaymentType { get; set; }

    //bank account used for the cash-on-delivery payout (otkupnina)
    public string BuyOutAccount { get; set; }

    public decimal ShippingPrice { get; set; }

    /// <summary>
    /// Master switch for the status-change emails. Off means inbound notify events are still stored
    /// verbatim (the D Express contract is unaffected), they simply never produce a customer email.
    /// </summary>
    public bool NotifyCustomerOnStatusChange { get; set; }

    /// <summary>
    /// Comma-separated D Express status codes that are worth emailing the customer about. Kept as a
    /// free-text CSV rather than a fixed list because D Express extends the status catalogue over time.
    /// Blank falls back to <see cref="DexpressDefaults.DEFAULT_CUSTOMER_NOTIFY_STATUS_CODES"/>.
    /// </summary>
    public string CustomerNotifyStatusCodes { get; set; }
}