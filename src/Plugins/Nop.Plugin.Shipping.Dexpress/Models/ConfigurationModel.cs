using Nop.Web.Framework.Models;
using Nop.Web.Framework.Mvc.ModelBinding;

namespace Nop.Plugin.Shipping.Dexpress.Models;

public record ConfigurationModel : BaseNopModel
{
    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.CClientId")]
    public string CClientId { get; set; }
    
    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.Username")]
    public string Username { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.Password")]
    public string Password { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.ApiUrl")]
    public string ApiUrl { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.Datetime")]
    public string Datetime { get; set; }
    
    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.Prefix")]
    public string Prefix { get; set; }
    
    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.RangeFrom")]
    public int RangeFrom { get; set; }
    
    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.RangeTo")]
    public int RangeTo { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.SenderName")]
    public string SenderName { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.SenderAddress")]
    public string SenderAddress { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.SenderAddressNum")]
    public string SenderAddressNum { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.SenderTownId")]
    public int SenderTownId { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.SenderContactName")]
    public string SenderContactName { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.SenderContactPhone")]
    public string SenderContactPhone { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.DeliveryTypeId")]
    public int DeliveryTypeId { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.PaymentBy")]
    public int PaymentBy { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.PaymentType")]
    public int PaymentType { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.BuyOutAccount")]
    public string BuyOutAccount { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.ShippingPrice")]
    public decimal ShippingPrice { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.NotifyCustomerOnStatusChange")]
    public bool NotifyCustomerOnStatusChange { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.Dex.Fields.CustomerNotifyStatusCodes")]
    public string CustomerNotifyStatusCodes { get; set; }
}