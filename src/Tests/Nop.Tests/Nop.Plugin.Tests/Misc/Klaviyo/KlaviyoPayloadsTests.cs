using FluentAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Nop.Plugin.Misc.Klaviyo.Services;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.Klaviyo;

[TestFixture]
public class KlaviyoPayloadsTests
{
    private const string Secret = "test-secret";

    private static JObject ToJson(object payload)
    {
        var json = JsonConvert.SerializeObject(payload, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });

        //keep timestamps as the exact strings sent to Klaviyo
        return JsonConvert.DeserializeObject<JObject>(json, new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });
    }

    [TestCase("+381 64 123 4567", "381", ExpectedResult = "+381641234567")]
    [TestCase("00381641234567", "381", ExpectedResult = "+381641234567")]
    [TestCase("064/123-4567", "381", ExpectedResult = "+381641234567")]
    [TestCase("064 123 4567", "", ExpectedResult = null)]
    [TestCase("641234567", "381", ExpectedResult = null)]
    [TestCase("+12", "381", ExpectedResult = null)]
    [TestCase("not a phone", "381", ExpectedResult = null)]
    [TestCase(null, "381", ExpectedResult = null)]
    public string ItConvertsPhoneNumbersToE164OrDropsThem(string phone, string countryCode)
    {
        return KlaviyoPayloads.NormalizePhone(phone, countryCode);
    }

    [TestCase("google", "google", ExpectedResult = true)]
    [TestCase(" Google ", "google", ExpectedResult = true)]
    [TestCase("GOOGLE", "acme, google", ExpectedResult = true)]
    [TestCase("Google LLC", "google", ExpectedResult = false)]
    [TestCase("googleplex", "google", ExpectedResult = false)]
    [TestCase("Casaba", "google", ExpectedResult = false)]
    [TestCase(null, "google", ExpectedResult = false)]
    [TestCase("", "google", ExpectedResult = false)]
    [TestCase("google", null, ExpectedResult = false)]
    [TestCase("google", " , ", ExpectedResult = false)]
    public bool ItExcludesOnlyCompaniesOnTheList(string company, string excludedCompanies)
    {
        return KlaviyoPayloads.IsExcludedCompany(company, excludedCompanies);
    }

    [Test]
    public void ItLeavesEmptyProfileFieldsOutSoTheyDontClearKlaviyoData()
    {
        var attributes = KlaviyoPayloads.ProfileAttributes(new KlaviyoProfile { Email = " ana@casaba.rs ", FirstName = "", LastName = "  ", City = "Novi Pazar" }, "381");

        attributes.Should().ContainKey("email").WhoseValue.Should().Be("ana@casaba.rs");
        attributes.Should().NotContainKeys("first_name", "last_name", "phone_number");
        ((Dictionary<string, object>)attributes["location"]).Should().ContainKey("city").And.HaveCount(1);
    }

    [Test]
    public void ItBuildsAnEventWithMetricProfileValueAndUniqueId()
    {
        var json = ToJson(KlaviyoPayloads.Event("Placed Order", new KlaviyoProfile { Email = "ana@casaba.rs" },
            new Dictionary<string, object> { ["OrderId"] = "123" }, 4999.999m, "RSD", "order-guid",
            new DateTime(2026, 12, 1, 10, 30, 0, DateTimeKind.Utc), "381"));

        var attributes = json["data"]!["attributes"]!;
        json["data"]!["type"]!.Value<string>().Should().Be("event");
        attributes["metric"]!["data"]!["attributes"]!["name"]!.Value<string>().Should().Be("Placed Order");
        attributes["profile"]!["data"]!["attributes"]!["email"]!.Value<string>().Should().Be("ana@casaba.rs");
        attributes["properties"]!["OrderId"]!.Value<string>().Should().Be("123");
        attributes["value"]!.Value<decimal>().Should().Be(5000.00m);
        attributes["value_currency"]!.Value<string>().Should().Be("RSD");
        attributes["unique_id"]!.Value<string>().Should().Be("order-guid");
        attributes["time"]!.Value<string>().Should().Be("2026-12-01T10:30:00+00:00");
    }

    [Test]
    public void ItSubscribesWithoutConsentTimeForALiveSignup()
    {
        var json = ToJson(KlaviyoPayloads.Subscribe([("ana@casaba.rs", DateTime.UtcNow.AddDays(-1))], "LIST1", historicalImport: false));

        var data = json["data"]!;
        data["type"]!.Value<string>().Should().Be("profile-subscription-bulk-create-job");
        data["attributes"]!["historical_import"].Should().BeNull();
        data["relationships"]!["list"]!["data"]!["id"]!.Value<string>().Should().Be("LIST1");

        var marketing = data["attributes"]!["profiles"]!["data"]![0]!["attributes"]!["subscriptions"]!["email"]!["marketing"]!;
        marketing["consent"]!.Value<string>().Should().Be("SUBSCRIBED");
        //Klaviyo rejects consented_at unless historical_import is set
        marketing["consented_at"].Should().BeNull();
    }

    [Test]
    public void ItSendsTheOriginalConsentTimeForAHistoricalImport()
    {
        var json = ToJson(KlaviyoPayloads.Subscribe([("ana@casaba.rs", new DateTime(2025, 5, 1, 8, 0, 0, DateTimeKind.Utc))], "LIST1", historicalImport: true));

        var data = json["data"]!;
        data["attributes"]!["historical_import"]!.Value<bool>().Should().BeTrue();
        data["attributes"]!["profiles"]!["data"]![0]!["attributes"]!["subscriptions"]!["email"]!["marketing"]!["consented_at"]!
            .Value<string>().Should().Be("2025-05-01T08:00:00+00:00");
    }

    [Test]
    public void ItUnsubscribesFromTheList()
    {
        var json = ToJson(KlaviyoPayloads.Unsubscribe(["ana@casaba.rs"], "LIST1"));

        json["data"]!["type"]!.Value<string>().Should().Be("profile-subscription-bulk-delete-job");
        json["data"]!["attributes"]!["profiles"]!["data"]![0]!["attributes"]!["subscriptions"]!["email"]!["marketing"]!["consent"]!
            .Value<string>().Should().Be("UNSUBSCRIBED");
        json["data"]!["relationships"]!["list"]!["data"]!["id"]!.Value<string>().Should().Be("LIST1");
    }

    [Test]
    public void ItBuildsABulkImportJob()
    {
        var json = ToJson(KlaviyoPayloads.BulkProfileImport([new KlaviyoProfile { Email = "a@casaba.rs" }, new KlaviyoProfile { Email = "b@casaba.rs" }], "381"));

        json["data"]!["type"]!.Value<string>().Should().Be("profile-bulk-import-job");
        json["data"]!["attributes"]!["profiles"]!["data"]!.Should().HaveCount(2);
    }

    [Test]
    public void ACartTokenRoundTrips()
    {
        var token = KlaviyoPayloads.CreateCartToken(42, Secret);

        KlaviyoPayloads.TryReadCartToken(token, Secret, out var customerId).Should().BeTrue();
        customerId.Should().Be(42);
    }

    [Test]
    public void ACartTokenForAnotherCustomerIsRejected()
    {
        var token = KlaviyoPayloads.CreateCartToken(42, Secret);
        var forged = "43" + token[2..];

        KlaviyoPayloads.TryReadCartToken(forged, Secret, out _).Should().BeFalse();
        KlaviyoPayloads.TryReadCartToken(token, "other-secret", out _).Should().BeFalse();
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("abc")]
    [TestCase("-abc")]
    [TestCase("0-abc")]
    [TestCase("12")]
    public void AMalformedCartTokenIsRejected(string token)
    {
        KlaviyoPayloads.TryReadCartToken(token, Secret, out _).Should().BeFalse();
    }
}
