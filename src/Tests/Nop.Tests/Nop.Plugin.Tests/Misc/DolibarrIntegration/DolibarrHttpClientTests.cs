using FluentAssertions;
using Nop.Plugin.Misc.DolibarrIntegration;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.DolibarrIntegration;

[TestFixture]
public class DolibarrHttpClientTests
{
    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("dolibarr.example.com")]
    [TestCase("ftp://dolibarr.example.com/")]
    [TestCase("/")]
    [TestCase("not a url")]
    public void ItNeverThrowsForAnUnusableUrl(string url)
    {
        var settings = new DolibarrIntegrationSettings { Enabled = true, Url = url, Token = "token" };

        Action act = () => _ = new DolibarrHttpClient(new HttpClient(new FakeHttpMessageHandler()), settings);

        act.Should().NotThrow();
    }

    [Test]
    public void ItAcceptsAnAbsoluteHttpOrHttpsUrl()
    {
        DolibarrHttpClient.IsValidBaseUrl("https://dolibarr.example.com/", out _).Should().BeTrue();
        DolibarrHttpClient.IsValidBaseUrl("http://dolibarr.example.com", out _).Should().BeTrue();
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("dolibarr.example.com")]
    [TestCase("ftp://dolibarr.example.com/")]
    public void ItRejectsAnEmptyMalformedOrWrongSchemeUrl(string url)
    {
        DolibarrHttpClient.IsValidBaseUrl(url, out _).Should().BeFalse();
    }

    [Test]
    public void ItIsNotConfiguredWhenDisabled()
    {
        var settings = new DolibarrIntegrationSettings { Enabled = false, Url = "https://dolibarr.example.com/", Token = "token" };

        DolibarrHttpClient.IsConfigured(settings).Should().BeFalse();
    }

    [Test]
    public void ItIsNotConfiguredWithAFreshSettingsInstance()
    {
        DolibarrHttpClient.IsConfigured(new DolibarrIntegrationSettings()).Should().BeFalse();
    }

    [Test]
    public void ItIsConfiguredWhenEnabledWithAValidUrl()
    {
        var settings = new DolibarrIntegrationSettings { Enabled = true, Url = "https://dolibarr.example.com/", Token = "token" };

        DolibarrHttpClient.IsConfigured(settings).Should().BeTrue();
    }
}
