using Nop.Plugin.Shipping.Dexpress.Domain;
using Nop.Web.Framework.Models;

namespace Nop.Plugin.Shipping.Dexpress.Models;

/// <summary>
/// View model for the municipality/town/street cascade widget rendered in the
/// <c>PublicWidgetZones.AddressBottom</c> zone of every public address form.
/// Deliberately NOT based on the core address model - the widget only injects the
/// three Dexpress fields, the surrounding form owns the rest of the address.
/// </summary>
public record DexpressAddressFieldsModel : BaseNopModel
{
    public DexpressAddressFieldsModel()
    {
        Municipalities = new List<Municipality>();
        Towns = new List<Town>();
        Streets = new List<Street>();
    }

    public IList<Municipality> Municipalities { get; set; }
    public List<Town> Towns { get; set; }
    public List<Street> Streets { get; set; }

    //nullable on purpose: a non-nullable int would make asp-for emit an implicit
    //data-val-required with a raw English message, and would block re-saving a pre-plugin
    //address that has no DexAddress row yet
    public int? MunicipalityId { get; set; }
    public int? TownId { get; set; }
    public int? StreetId { get; set; }

    //requiredness of the core rows the widget would otherwise hide (from the surrounding
    //AddressModel): IAddressService.IsAddressValidAsync re-checks these at display time, so a
    //required field must stay visible or the saved address is never listed in checkout
    public bool StreetAddress2Required { get; set; }
    public bool FaxRequired { get; set; }
}
