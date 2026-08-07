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
}