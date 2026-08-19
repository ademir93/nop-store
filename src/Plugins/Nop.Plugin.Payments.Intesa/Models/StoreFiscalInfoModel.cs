using Nop.Web.Framework.Models;
using Nop.Web.Framework.Mvc.ModelBinding;

namespace Nop.Plugin.Payments.Intesa.Models;

/// <summary>
/// Represents the store fiscal info model (the PIB and company registration number fields
/// injected into the admin store details page)
/// </summary>
public record StoreFiscalInfoModel : BaseNopModel
{
    public int StoreId { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.CompanyPib")]
    public string Pib { get; set; }

    [NopResourceDisplayName("Plugins.Payments.Intesa.Fields.CompanyRegistrationNumber")]
    public string CompanyRegistrationNumber { get; set; }
}
