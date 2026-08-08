using Nop.Web.Framework.Models;

namespace Nop.Plugin.Payments.Intesa.Models;

/// <summary>
/// Represents the public "payment info" checkout step model
/// </summary>
public record PaymentInfoModel : BaseNopModel
{
    /// <summary>
    /// Gets or sets the text shown to the customer before redirection to the bank
    /// </summary>
    public string DescriptionText { get; set; }
}
