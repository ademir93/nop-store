using FluentValidation;
using Nop.Plugin.Misc.DolibarrIntegration.Models;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using Nop.Services.Localization;
using Nop.Web.Framework.Validators;

namespace Nop.Plugin.Misc.DolibarrIntegration.Validators;

/// <summary>
/// Represents configuration model validator
/// </summary>
public class ConfigurationValidator : BaseNopValidator<ConfigurationModel>
{
    #region Ctor

    public ConfigurationValidator(ILocalizationService localizationService)
    {
        //an empty URL is a valid, "unconfigured" state; only reject a URL that was actually entered but is unusable
        RuleFor(model => model.Url)
            .Must(url => string.IsNullOrWhiteSpace(url) || Uri.TryCreate(url, UriKind.Absolute, out _))
            .WithMessageAwait(localizationService.GetResourceAsync("Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url.NotAbsolute"));

        RuleFor(model => model.Url)
            .Must(url => string.IsNullOrWhiteSpace(url) || DolibarrHttpClient.IsValidBaseUrl(url, out _))
            .WithMessageAwait(localizationService.GetResourceAsync("Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url.InvalidScheme"))
            .When(model => string.IsNullOrWhiteSpace(model.Url) || Uri.TryCreate(model.Url, UriKind.Absolute, out _));

        //an empty size attribute name would make every paid order with attributes fail to send once enabled
        RuleFor(model => model.SizeAttributeName)
            .NotEmpty()
            .WithMessageAwait(localizationService.GetResourceAsync("Plugins.Misc.DolibarrIntegration.Configuration.Fields.SizeAttributeName.Required"))
            .When(model => model.Enabled);

        //the key is all that protects the reports, so a short one is refused; empty turns the reports off
        RuleFor(model => model.ReportsKey)
            .MinimumLength(DolibarrIntegrationDefaults.ReportsKeyMinLength)
            .WithMessageAwait(localizationService.GetResourceAsync("Plugins.Misc.DolibarrIntegration.Configuration.Fields.ReportsKey.TooShort"))
            .When(model => !string.IsNullOrWhiteSpace(model.ReportsKey));
    }

    #endregion
}
