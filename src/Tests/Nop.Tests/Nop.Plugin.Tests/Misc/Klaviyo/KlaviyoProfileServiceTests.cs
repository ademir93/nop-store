using System.Net;
using FluentAssertions;
using Moq;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Messages;
using Nop.Plugin.Misc.Klaviyo;
using Nop.Plugin.Misc.Klaviyo.Services;
using Nop.Services.Common;
using Nop.Services.Customers;
using Nop.Services.Directory;
using Nop.Services.Localization;
using Nop.Services.Logging;
using Nop.Services.Messages;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.Klaviyo;

[TestFixture]
public class KlaviyoProfileServiceTests
{
    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
        }
    }

    private CountingHandler _handler;
    private Mock<ICustomerService> _customerService;
    private Mock<IAddressService> _addressService;
    private KlaviyoProfileService _service;

    [SetUp]
    public void SetUp()
    {
        var settings = new KlaviyoSettings
        {
            PrivateApiKey = "pk_test",
            NewsletterListId = "LIST1",
            SyncNewsletter = true,
            SyncProfiles = true,
            ExcludedCompanies = "google"
        };

        _handler = new CountingHandler();
        _customerService = new Mock<ICustomerService>();
        _customerService.Setup(s => s.IsRegisteredAsync(It.IsAny<Customer>(), It.IsAny<bool>())).ReturnsAsync(true);
        _addressService = new Mock<IAddressService>();

        _service = new KlaviyoProfileService(_addressService.Object,
            new Mock<ICountryService>().Object,
            _customerService.Object,
            new Mock<IGenericAttributeService>().Object,
            new Mock<ILanguageService>().Object,
            new Mock<ILogger>().Object,
            new Mock<INewsLetterSubscriptionService>().Object,
            new KlaviyoHttpClient(new HttpClient(_handler), settings, new Mock<ILogger>().Object),
            settings);
    }

    [Test]
    public async Task ACustomerOfAnExcludedCompanyHasNoProfile()
    {
        var profile = await _service.BuildProfileAsync(new Customer { Email = "ana@google.com", Company = "Google" });

        profile.Should().BeNull();
    }

    [Test]
    public async Task ACustomerIsExcludedByTheirBillingAddressCompany()
    {
        _addressService.Setup(s => s.GetAddressByIdAsync(7)).ReturnsAsync(new Address { Id = 7, Email = "ana@google.com", Company = "google" });

        var profile = await _service.BuildProfileAsync(new Customer { Email = "ana@google.com", BillingAddressId = 7 });

        profile.Should().BeNull();
    }

    [Test]
    public async Task AnOrderAddressOfAnExcludedCompanyHasNoProfile()
    {
        var profile = await _service.BuildProfileAsync(new Address { Email = "ana@google.com", Company = "GOOGLE" }, null);

        profile.Should().BeNull();
    }

    [Test]
    public async Task AnyOtherCompanyStillGetsAProfile()
    {
        var profile = await _service.BuildProfileAsync(new Customer { Email = "ana@casaba.rs", Company = "Google LLC" });

        profile.Should().NotBeNull();
    }

    [Test]
    public async Task ItDoesNotSyncAnExcludedCustomer()
    {
        await _service.SyncProfileAsync(new Customer { Email = "ana@google.com", Company = "google" }, force: true);

        _handler.Calls.Should().Be(0);
    }

    [Test]
    public async Task ItDoesNotSubscribeOrUnsubscribeAnExcludedCustomersEmail()
    {
        _customerService.Setup(s => s.GetCustomerByEmailAsync("ana@google.com")).ReturnsAsync(new Customer { Email = "ana@google.com", Company = "google" });
        var subscription = new NewsLetterSubscription { Email = "ana@google.com" };

        await _service.SubscribeAsync(subscription);
        await _service.UnsubscribeAsync(subscription);

        _handler.Calls.Should().Be(0);
    }

    [Test]
    public async Task ItStillSubscribesAnEmailWithoutACustomerAccount()
    {
        await _service.SubscribeAsync(new NewsLetterSubscription { Email = "guest@casaba.rs" });

        _handler.Calls.Should().Be(1);
    }
}
