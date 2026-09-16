using System.Globalization;
using System.Net;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using Nop.Plugin.Misc.DolibarrIntegration;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;
using Nop.Plugin.Misc.DolibarrIntegration.Exceptions;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.DolibarrIntegration;

[TestFixture]
public class DolibarrHttpClientTests
{
    private static DolibarrHttpClient CreateClient(FakeHttpMessageHandler handler)
    {
        var settings = new DolibarrIntegrationSettings { Enabled = true, Url = "https://dolibarr.example.com/", Token = "token" };

        return new DolibarrHttpClient(new HttpClient(handler), settings);
    }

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

    [Test]
    public async Task ItSendsAnObjectBodyWithOrderIdAndItems()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        var client = CreateClient(handler);

        await client.NotifyOrderCompletedAsync(new OrderCompletedRequest
        {
            OrderId = 1001,
            Items =
            [
                new OrderCompletedRequestItem { ProductId = 55, Attribute = "Veličina", AttributeValue = "M", Quantity = 2 }
            ]
        });

        handler.Requests.Should().HaveCount(1);
        var body = JObject.Parse(handler.Requests[0].Body);

        JToken.DeepEquals(body, JObject.Parse("""
            {
              "orderid": 1001,
              "items": [
                { "productid": 55, "attribute": "Veličina", "attributeValue": "M", "quantity": 2 }
              ]
            }
            """)).Should().BeTrue();
    }

    [Test]
    public async Task ItOmitsTheAttributePairWhenALineHasNoAttributes()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        var client = CreateClient(handler);

        await client.NotifyOrderCompletedAsync(new OrderCompletedRequest
        {
            OrderId = 1001,
            Items = [new OrderCompletedRequestItem { ProductId = 55, Quantity = 2 }]
        });

        var body = JObject.Parse(handler.Requests[0].Body);

        JToken.DeepEquals(body, JObject.Parse("""
            {
              "orderid": 1001,
              "items": [
                { "productid": 55, "quantity": 2 }
              ]
            }
            """)).Should().BeTrue();
    }

    [Test]
    public async Task ItDeserializesAFreshApplicationResponse()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK,
            "{\"already_completed\":false,\"items\":[{\"fk_product\":7,\"stock_movement_id\":99,\"stock_reel\":12.5}]}");
        var client = CreateClient(handler);

        var response = await client.NotifyOrderCompletedAsync(new OrderCompletedRequest
        {
            OrderId = 1001,
            Items = [new OrderCompletedRequestItem { ProductId = 55, Quantity = 2 }]
        });

        response.AlreadyCompleted.Should().BeFalse();
        response.Items.Should().ContainSingle();
        response.Items[0].FkProduct.Should().Be(7);
        response.Items[0].StockMovementId.Should().Be(99);
        response.Items[0].StockReel.Should().Be(12.5m);
    }

    [Test]
    public async Task ItDeserializesAnAlreadyCompletedReplayResponse()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":true,\"items\":[]}");
        var client = CreateClient(handler);

        var response = await client.NotifyOrderCompletedAsync(new OrderCompletedRequest
        {
            OrderId = 1001,
            Items = [new OrderCompletedRequestItem { ProductId = 55, Quantity = 2 }]
        });

        response.AlreadyCompleted.Should().BeTrue();
    }

    [TestCase(HttpStatusCode.BadRequest)]
    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.Conflict)]
    [TestCase(HttpStatusCode.InternalServerError)]
    public async Task ItThrowsADolibarrApiExceptionCarryingTheStatusCodeOnAnyFailure(HttpStatusCode statusCode)
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(statusCode, "{\"error\":\"items is required\"}");
        var client = CreateClient(handler);

        Func<Task> act = () => client.NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });

        (await act.Should().ThrowAsync<DolibarrApiException>())
            .Which.Should().Match<DolibarrApiException>(ex =>
                ex.StatusCode == statusCode && ex.ResponseBody.Contains("items is required"));
    }

    [Test]
    public async Task ItSerializesAndDeserializesNumbersIdenticallyUnderASerbianAndAnInvariantCulture()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            //sr-Latn-RS groups thousands with "." and separates decimals with "," - JSON must never pick that up
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sr-Latn-RS");

            var handler = new FakeHttpMessageHandler();
            handler.EnqueueResponse(HttpStatusCode.OK,
                "{\"already_completed\":false,\"items\":[{\"fk_product\":7,\"stock_movement_id\":99,\"stock_reel\":1234.5}]}");
            var client = CreateClient(handler);

            var response = await client.NotifyOrderCompletedAsync(new OrderCompletedRequest
            {
                OrderId = 100001,
                Items = [new OrderCompletedRequestItem { ProductId = 55, Quantity = 1500 }]
            });

            var body = handler.Requests[0].Body;
            //sr-Latn-RS would group thousands with "." (e.g. "100.001") if culture leaked into number formatting
            body.Should().Contain("\"orderid\":100001").And.Contain("\"quantity\":1500")
                .And.NotContain("100.001").And.NotContain("1.500");

            response.Items[0].StockReel.Should().Be(1234.5m);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }
}
