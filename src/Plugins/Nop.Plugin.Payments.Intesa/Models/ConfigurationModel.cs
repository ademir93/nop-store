using Microsoft.AspNetCore.Mvc.Rendering;
using Nop.Web.Framework.Models;
using Nop.Web.Framework.Mvc.ModelBinding;

namespace Nop.Plugin.Payments.Intesa.Models;

/// <summary>
/// Represents the plugin configuration model
/// </summary>
public record ConfigurationModel : BaseNopModel
{
    public int ActiveStoreScopeConfiguration { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.ClientId")]
    public string ClientId { get; set; }
    public bool ClientId_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.StoreKey")]
    public string StoreKey { get; set; }
    public bool StoreKey_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.GatewayUrl")]
    public string GatewayUrl { get; set; }
    public bool GatewayUrl_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.TransactionType")]
    public string TransactionType { get; set; }
    public bool TransactionType_OverrideForStore { get; set; }
    public IList<SelectListItem> TransactionTypeValues { get; set; } = new List<SelectListItem>();

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.HashAlgorithm")]
    public string HashAlgorithm { get; set; }
    public bool HashAlgorithm_OverrideForStore { get; set; }
    public IList<SelectListItem> HashAlgorithmValues { get; set; } = new List<SelectListItem>();

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.Language")]
    public string Language { get; set; }
    public bool Language_OverrideForStore { get; set; }
    public IList<SelectListItem> LanguageValues { get; set; } = new List<SelectListItem>();

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.StoreType")]
    public string StoreType { get; set; }
    public bool StoreType_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.CurrencyCode")]
    public string CurrencyCode { get; set; }
    public bool CurrencyCode_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.RefreshTime")]
    public int RefreshTime { get; set; }
    public bool RefreshTime_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.Instalment")]
    public string Instalment { get; set; }
    public bool Instalment_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.ShopUrl")]
    public string ShopUrl { get; set; }
    public bool ShopUrl_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.PassBillingInfo")]
    public bool PassBillingInfo { get; set; }
    public bool PassBillingInfo_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.AdditionalFee")]
    public decimal AdditionalFee { get; set; }
    public bool AdditionalFee_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.AdditionalFeePercentage")]
    public bool AdditionalFeePercentage { get; set; }
    public bool AdditionalFeePercentage_OverrideForStore { get; set; }
}
