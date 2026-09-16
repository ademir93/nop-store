using FluentAssertions;
using Nop.Plugin.Misc.DolibarrIntegration.Models;
using Nop.Plugin.Misc.DolibarrIntegration.Validators;
using Nop.Services.Localization;
using Nop.Tests.Nop.Services.Tests;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.DolibarrIntegration;

[TestFixture]
public class ConfigurationValidatorTests : ServiceTest
{
    private ConfigurationValidator _validator;

    [OneTimeSetUp]
    public void SetUp()
    {
        _validator = new ConfigurationValidator(GetService<ILocalizationService>());
    }

    [Test]
    public async Task ItAllowsAnEmptyUrlAsAnUnconfiguredState()
    {
        var result = await _validator.ValidateAsync(new ConfigurationModel { Url = string.Empty });
        result.IsValid.Should().BeTrue();

        result = await _validator.ValidateAsync(new ConfigurationModel { Url = null });
        result.IsValid.Should().BeTrue();
    }

    [Test]
    public async Task ItAllowsAValidAbsoluteHttpOrHttpsUrl()
    {
        var result = await _validator.ValidateAsync(new ConfigurationModel { Url = "https://dolibarr.example.com/" });
        result.IsValid.Should().BeTrue();

        result = await _validator.ValidateAsync(new ConfigurationModel { Url = "http://dolibarr.example.com" });
        result.IsValid.Should().BeTrue();
    }

    [Test]
    public async Task ItRejectsASchemeLessUrl()
    {
        var result = await _validator.ValidateAsync(new ConfigurationModel { Url = "dolibarr.example.com" });
        result.IsValid.Should().BeFalse();
    }

    [Test]
    public async Task ItRejectsAUrlWithAnUnsupportedScheme()
    {
        var result = await _validator.ValidateAsync(new ConfigurationModel { Url = "ftp://dolibarr.example.com/" });
        result.IsValid.Should().BeFalse();
    }

    [Test]
    public async Task ItRejectsAnEmptySizeAttributeNameWhenEnabled()
    {
        var result = await _validator.ValidateAsync(new ConfigurationModel { Enabled = true, SizeAttributeName = string.Empty });
        result.IsValid.Should().BeFalse();

        result = await _validator.ValidateAsync(new ConfigurationModel { Enabled = true, SizeAttributeName = null });
        result.IsValid.Should().BeFalse();
    }

    [Test]
    public async Task ItAllowsAnEmptySizeAttributeNameWhenDisabled()
    {
        var result = await _validator.ValidateAsync(new ConfigurationModel { Enabled = false, SizeAttributeName = string.Empty });
        result.IsValid.Should().BeTrue();
    }

    [Test]
    public async Task ItAllowsANonEmptySizeAttributeNameWhenEnabled()
    {
        var result = await _validator.ValidateAsync(new ConfigurationModel { Enabled = true, SizeAttributeName = "Veličina" });
        result.IsValid.Should().BeTrue();
    }
}
