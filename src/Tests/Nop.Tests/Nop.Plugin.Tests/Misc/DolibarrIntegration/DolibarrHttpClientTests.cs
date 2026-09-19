using System.Globalization;
using System.Net;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using Nop.Core.Domain.Customers;
using Nop.Plugin.Misc.DolibarrIntegration;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;
using Nop.Plugin.Misc.DolibarrIntegration.Exceptions;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using Nop.Services.Logging;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.DolibarrIntegration;

[TestFixture]
public class DolibarrHttpClientTests
{
    //a distinctive value that must never leak into a log entry or an exception message
    private const string SecretToken = "sekretni-dolibarr-token-12345";

    private static DolibarrHttpClient CreateClient(FakeHttpMessageHandler handler, Mock<ILogger> logger = null)
    {
        var settings = new DolibarrIntegrationSettings { Enabled = true, Url = "https://dolibarr.example.com/", Token = SecretToken };

        return new DolibarrHttpClient(new HttpClient(handler), settings, (logger ?? new Mock<ILogger>()).Object);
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

        Action act = () => _ = new DolibarrHttpClient(new HttpClient(new FakeHttpMessageHandler()), settings, new Mock<ILogger>().Object);

        act.Should().NotThrow();
    }

    [Test]
    public void ItSetsAnExplicitShortTimeoutRatherThanRelyingOnTheDefault()
    {
        var httpClient = new HttpClient(new FakeHttpMessageHandler());
        var settings = new DolibarrIntegrationSettings { Enabled = true, Url = "https://dolibarr.example.com/", Token = "token" };

        _ = new DolibarrHttpClient(httpClient, settings, new Mock<ILogger>().Object);

        httpClient.Timeout.Should().Be(DolibarrIntegrationDefaults.RequestTimeout);
        httpClient.Timeout.Should().BeLessThan(TimeSpan.FromSeconds(30));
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

    [TestCase(HttpStatusCode.Unauthorized, DolibarrApiFailureReason.AuthenticationRejected)]
    [TestCase(HttpStatusCode.Forbidden, DolibarrApiFailureReason.AuthenticationRejected)]
    [TestCase(HttpStatusCode.NotFound, DolibarrApiFailureReason.EndpointNotFound)]
    [TestCase(HttpStatusCode.BadRequest, DolibarrApiFailureReason.RequestFailed)]
    [TestCase(HttpStatusCode.InternalServerError, DolibarrApiFailureReason.RequestFailed)]
    public async Task ItClassifiesAnAuthRejectionAndAMissingEndpointSeparatelyFromAnyOtherFailure(
        HttpStatusCode statusCode, DolibarrApiFailureReason expectedReason)
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(statusCode, "{\"error\":\"nope\"}");
        var client = CreateClient(handler);

        Func<Task> act = () => client.NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });

        (await act.Should().ThrowAsync<DolibarrApiException>()).Which.Reason.Should().Be(expectedReason);
    }

    [Test]
    public async Task ItClassifiesATimeoutSeparatelyFromAConnectionFailure()
    {
        var timeoutHandler = new FakeHttpMessageHandler();
        timeoutHandler.EnqueueException(new TaskCanceledException("timed out", new TimeoutException()));
        var timeoutClient = CreateClient(timeoutHandler);

        Func<Task> timeoutAct = () => timeoutClient.NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });
        (await timeoutAct.Should().ThrowAsync<DolibarrApiException>()).Which.Reason.Should().Be(DolibarrApiFailureReason.Timeout);

        var connectionHandler = new FakeHttpMessageHandler();
        connectionHandler.EnqueueException(new HttpRequestException("connection refused"));
        var connectionClient = CreateClient(connectionHandler);

        Func<Task> connectionAct = () => connectionClient.NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });
        (await connectionAct.Should().ThrowAsync<DolibarrApiException>()).Which.Reason.Should().Be(DolibarrApiFailureReason.ConnectionFailure);
    }

    [Test]
    public async Task ItLogsTheOrderTheLineTheEndpointAndTheStatusOnAFailedCall()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.BadRequest, "{\"error\":\"items is required\"}");
        var logger = new Mock<ILogger>();
        var client = CreateClient(handler, logger);

        Func<Task> act = () => client.NotifyOrderCompletedAsync(new OrderCompletedRequest
        {
            OrderId = 1001,
            Items = [new OrderCompletedRequestItem { ProductId = 55, Quantity = 2 }]
        });

        await act.Should().ThrowAsync<DolibarrApiException>();

        logger.Verify(l => l.ErrorAsync(
            It.Is<string>(message =>
                message.Contains("1001") &&
                message.Contains("55") &&
                message.Contains(DolibarrIntegrationDefaults.OrderCompletedPath) &&
                message.Contains("400")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
    }

    [TestCase(HttpStatusCode.Unauthorized)]
    public async Task ItLogsATimeoutAConnectionFailureAndAnAuthRejectionAsDistinctFromEachOther(HttpStatusCode authRejectionStatus)
    {
        var loggedMessages = new List<string>();
        void Capture(Mock<ILogger> logger) =>
            logger.Setup(l => l.ErrorAsync(It.IsAny<string>(), It.IsAny<Exception>(), It.IsAny<Customer>()))
                .Callback<string, Exception, Customer>((message, _, _) => loggedMessages.Add(message))
                .Returns(Task.CompletedTask);

        var timeoutLogger = new Mock<ILogger>();
        Capture(timeoutLogger);
        var timeoutHandler = new FakeHttpMessageHandler();
        timeoutHandler.EnqueueException(new TaskCanceledException("timed out", new TimeoutException()));
        Func<Task> timeoutAct = () => CreateClient(timeoutHandler, timeoutLogger).NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });
        await timeoutAct.Should().ThrowAsync<DolibarrApiException>();

        var connectionLogger = new Mock<ILogger>();
        Capture(connectionLogger);
        var connectionHandler = new FakeHttpMessageHandler();
        connectionHandler.EnqueueException(new HttpRequestException("connection refused"));
        Func<Task> connectionAct = () => CreateClient(connectionHandler, connectionLogger).NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });
        await connectionAct.Should().ThrowAsync<DolibarrApiException>();

        var authLogger = new Mock<ILogger>();
        Capture(authLogger);
        var authHandler = new FakeHttpMessageHandler();
        authHandler.EnqueueResponse(authRejectionStatus, "{\"error\":\"bad token\"}");
        Func<Task> authAct = () => CreateClient(authHandler, authLogger).NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });
        await authAct.Should().ThrowAsync<DolibarrApiException>();

        loggedMessages.Should().HaveCount(3);
        loggedMessages.Distinct().Should().HaveCount(3, "a timeout, a connection failure and an authentication rejection must read differently in the log");
        loggedMessages[0].Should().Contain(nameof(DolibarrApiFailureReason.Timeout));
        loggedMessages[1].Should().Contain(nameof(DolibarrApiFailureReason.ConnectionFailure));
        loggedMessages[2].Should().Contain(nameof(DolibarrApiFailureReason.AuthenticationRejected));
    }

    [Test]
    public async Task ItNeverLeaksTheApiTokenIntoALogEntryOrAnExceptionMessageOnAnyFailureMode()
    {
        var logger = new Mock<ILogger>();
        var loggedText = new List<string>();
        logger.Setup(l => l.ErrorAsync(It.IsAny<string>(), It.IsAny<Exception>(), It.IsAny<Customer>()))
            .Callback<string, Exception, Customer>((message, exception, _) =>
            {
                loggedText.Add(message);
                if (exception is not null)
                    loggedText.Add(exception.ToString());
            })
            .Returns(Task.CompletedTask);

        //a rejected call, a server error and a timeout - the three transport-seam scenarios this ticket requires
        var rejectedHandler = new FakeHttpMessageHandler();
        rejectedHandler.EnqueueResponse(HttpStatusCode.Unauthorized, "{\"error\":\"bad token\"}");
        Func<Task> rejectedAct = () => CreateClient(rejectedHandler, logger).NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });
        var rejectedException = (await rejectedAct.Should().ThrowAsync<DolibarrApiException>()).Which;

        var serverErrorHandler = new FakeHttpMessageHandler();
        serverErrorHandler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");
        Func<Task> serverErrorAct = () => CreateClient(serverErrorHandler, logger).NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });
        var serverErrorException = (await serverErrorAct.Should().ThrowAsync<DolibarrApiException>()).Which;

        var timeoutHandler = new FakeHttpMessageHandler();
        timeoutHandler.EnqueueException(new TaskCanceledException("timed out", new TimeoutException()));
        Func<Task> timeoutAct = () => CreateClient(timeoutHandler, logger).NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });
        var timeoutException = (await timeoutAct.Should().ThrowAsync<DolibarrApiException>()).Which;

        loggedText.Should().NotBeEmpty();
        loggedText.Should().OnlyContain(text => !text.Contains(SecretToken));
        rejectedException.Message.Should().NotContain(SecretToken);
        serverErrorException.Message.Should().NotContain(SecretToken);
        timeoutException.Message.Should().NotContain(SecretToken);
    }

    [Test]
    public async Task ItSendsAnObjectBodyWithOrderIdReversalIdAndItemsForAReversal()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_reversed\":false,\"items\":[]}");
        var client = CreateClient(handler);

        await client.NotifyOrderReversalAsync(new OrderReversalRequest
        {
            OrderId = 1001,
            ReversalId = "CANCEL-1001",
            Items = [new OrderReversalRequestItem { ProductId = 55, Quantity = 2 }]
        });

        handler.Requests.Should().HaveCount(1);
        handler.Requests[0].Uri.AbsolutePath.Should().EndWith("/order_reversal");
        var body = JObject.Parse(handler.Requests[0].Body);

        JToken.DeepEquals(body, JObject.Parse("""
            {
              "orderid": 1001,
              "reversalid": "CANCEL-1001",
              "items": [
                { "productid": 55, "quantity": 2 }
              ]
            }
            """)).Should().BeTrue();
    }

    [Test]
    public async Task ItDeserializesAReversalResponse()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK,
            "{\"already_reversed\":false,\"items\":[{\"fk_product\":5,\"stock_movement_id\":900,\"stock_in_webshop_warehouse\":4}]}");
        var client = CreateClient(handler);

        var response = await client.NotifyOrderReversalAsync(new OrderReversalRequest
        {
            OrderId = 1001,
            ReversalId = "CANCEL-1001",
            Items = [new OrderReversalRequestItem { ProductId = 55, Quantity = 2 }]
        });

        response.AlreadyReversed.Should().BeFalse();
        response.Items.Should().ContainSingle();
        response.Items[0].FkProduct.Should().Be(5);
        response.Items[0].StockMovementId.Should().Be(900);
        response.Items[0].StockInWebshopWarehouse.Should().Be(4m);
    }

    [Test]
    public async Task ItDeserializesAnAlreadyReversedReplayResponse()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_reversed\":true,\"items\":[]}");
        var client = CreateClient(handler);

        var response = await client.NotifyOrderReversalAsync(new OrderReversalRequest
        {
            OrderId = 1001,
            ReversalId = "CANCEL-1001",
            Items = [new OrderReversalRequestItem { ProductId = 55, Quantity = 2 }]
        });

        response.AlreadyReversed.Should().BeTrue();
    }

    [TestCase(HttpStatusCode.BadRequest)]
    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.Conflict)]
    [TestCase(HttpStatusCode.InternalServerError)]
    public async Task ItThrowsADolibarrApiExceptionCarryingTheStatusCodeOnAnyReversalFailure(HttpStatusCode statusCode)
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(statusCode, "{\"error\":\"orderid is required\"}");
        var client = CreateClient(handler);

        Func<Task> act = () => client.NotifyOrderReversalAsync(new OrderReversalRequest { OrderId = 1001, ReversalId = "CANCEL-1001" });

        (await act.Should().ThrowAsync<DolibarrApiException>())
            .Which.Should().Match<DolibarrApiException>(ex =>
                ex.StatusCode == statusCode && ex.ResponseBody.Contains("orderid is required"));
    }

    [Test]
    public async Task ItLogsTheOrderTheReversalIdTheLineTheEndpointAndTheStatusOnAFailedReversalCall()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.Conflict, "{\"error\":\"nothing outstanding\"}");
        var logger = new Mock<ILogger>();
        var client = CreateClient(handler, logger);

        Func<Task> act = () => client.NotifyOrderReversalAsync(new OrderReversalRequest
        {
            OrderId = 1001,
            ReversalId = "CANCEL-1001",
            Items = [new OrderReversalRequestItem { ProductId = 55, Quantity = 2 }]
        });

        await act.Should().ThrowAsync<DolibarrApiException>();

        logger.Verify(l => l.ErrorAsync(
            It.Is<string>(message =>
                message.Contains("1001") &&
                message.Contains("CANCEL-1001") &&
                message.Contains("55") &&
                message.Contains(DolibarrIntegrationDefaults.OrderReversalPath) &&
                message.Contains("409")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
    }

    [Test]
    public async Task ItNeverLeaksTheApiTokenOnAFailedReversalCall()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.Unauthorized, "{\"error\":\"bad token\"}");
        var logger = new Mock<ILogger>();
        var loggedText = new List<string>();
        logger.Setup(l => l.ErrorAsync(It.IsAny<string>(), It.IsAny<Exception>(), It.IsAny<Customer>()))
            .Callback<string, Exception, Customer>((message, _, _) => loggedText.Add(message))
            .Returns(Task.CompletedTask);
        var client = CreateClient(handler, logger);

        Func<Task> act = () => client.NotifyOrderReversalAsync(new OrderReversalRequest { OrderId = 1001, ReversalId = "CANCEL-1001" });

        var exception = (await act.Should().ThrowAsync<DolibarrApiException>()).Which;

        loggedText.Should().NotBeEmpty();
        loggedText.Should().OnlyContain(text => !text.Contains(SecretToken));
        exception.Message.Should().NotContain(SecretToken);
    }

    [Test]
    public async Task ItDeserializesAStatusResponse()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK,
            "{\"status\":\"ok\",\"dolibarr_version\":\"19.0.1\",\"module_version\":\"1.2\",\"server_time\":\"2026-01-01T00:00:00Z\",\"webshop_warehouse_id\":3,\"pending_transfers\":2}");
        var client = CreateClient(handler);

        var response = await client.GetStatusAsync();

        handler.Requests.Should().ContainSingle();
        handler.Requests[0].Uri.AbsolutePath.Should().EndWith("/status");
        response.Status.Should().Be("ok");
        response.DolibarrVersion.Should().Be("19.0.1");
        response.ModuleVersion.Should().Be("1.2");
        response.WebshopWarehouseId.Should().Be(3);
        response.PendingTransfers.Should().Be(2);
    }

    private static List<string> CaptureInformation(Mock<ILogger> logger)
    {
        var messages = new List<string>();
        logger.Setup(l => l.InformationAsync(It.IsAny<string>(), It.IsAny<Exception>(), It.IsAny<Customer>()))
            .Callback<string, Exception, Customer>((message, _, _) => messages.Add(message))
            .Returns(Task.CompletedTask);

        return messages;
    }

    [Test]
    public async Task ItLogsTheRequestAndTheOutcomeOfASuccessfulOrderCompletedCallWithoutTheToken()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK,
            "{\"already_completed\":false,\"items\":[{\"fk_product\":55,\"stock_movement_id\":900,\"stock_reel\":8}]}");
        var logger = new Mock<ILogger>();
        var messages = CaptureInformation(logger);

        await CreateClient(handler, logger).NotifyOrderCompletedAsync(new OrderCompletedRequest
        {
            OrderId = 1001,
            Items = [new OrderCompletedRequestItem { ProductId = 55, Attribute = "Size", AttributeValue = "M", Quantity = 2 }]
        });

        messages.Should().HaveCount(2);
        messages[0].Should().Contain("API call started").And.Contain(DolibarrIntegrationDefaults.OrderCompletedPath)
            .And.Contain("target=https://dolibarr.example.com:443").And.Contain("orderId=1001").And.Contain("productId=55 qty=2 Size=M");
        messages[1].Should().Contain("API call succeeded").And.Contain("status=200 (OK)").And.Contain("alreadyCompleted=False")
            .And.Contain("productId=55 movementId=900 stock=8").And.Contain("elapsedMs=");
        messages.Should().OnlyContain(message => !message.Contains(SecretToken));
    }

    [Test]
    public async Task ItLogsAReplayedOrderCompletedCallAsAlreadyCompleted()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":true,\"items\":[]}");
        var logger = new Mock<ILogger>();
        var messages = CaptureInformation(logger);

        await CreateClient(handler, logger).NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });

        messages.Should().Contain(message => message.Contains("API call succeeded") && message.Contains("alreadyCompleted=True"));
    }

    [Test]
    public async Task ItLogsAWarningWhenASuccessfulCallHasNoUsableBody()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "null");
        var logger = new Mock<ILogger>();

        await CreateClient(handler, logger).NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });

        logger.Verify(l => l.WarningAsync(
            It.Is<string>(message => message.Contains("no usable body") && message.Contains("orderId=1001")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
    }

    [Test]
    public async Task ItLogsTheRequestAndTheOutcomeOfASuccessfulReversalCall()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK,
            "{\"already_reversed\":false,\"items\":[{\"fk_product\":55,\"stock_movement_id\":901,\"stock_in_webshop_warehouse\":10}]}");
        var logger = new Mock<ILogger>();
        var messages = CaptureInformation(logger);

        await CreateClient(handler, logger).NotifyOrderReversalAsync(new OrderReversalRequest
        {
            OrderId = 1001,
            ReversalId = "CANCEL-1001",
            Items = [new OrderReversalRequestItem { ProductId = 55, Quantity = 2 }]
        });

        messages.Should().HaveCount(2);
        messages[0].Should().Contain("API call started").And.Contain(DolibarrIntegrationDefaults.OrderReversalPath)
            .And.Contain("reversalId=CANCEL-1001").And.Contain("productId=55 qty=2");
        messages[1].Should().Contain("API call succeeded").And.Contain("alreadyReversed=False").And.Contain("productId=55 movementId=901 stock=10");
    }

    [Test]
    public async Task ItLogsTheRequestAndTheOutcomeOfAStatusCall()
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK,
            "{\"status\":\"ok\",\"dolibarr_version\":\"19.0.1\",\"module_version\":\"1.2\",\"server_time\":\"2026-01-01T00:00:00Z\",\"webshop_warehouse_id\":3,\"pending_transfers\":2}");
        var logger = new Mock<ILogger>();
        var messages = CaptureInformation(logger);

        await CreateClient(handler, logger).GetStatusAsync();

        messages.Should().HaveCount(2);
        messages[0].Should().Contain("API call started").And.Contain(DolibarrIntegrationDefaults.StatusPath);
        messages[1].Should().Contain("API call succeeded").And.Contain("dolibarrVersion=19.0.1").And.Contain("moduleVersion=1.2")
            .And.Contain("pendingTransfers=2");
    }

    [Test]
    public async Task ItNeverLogsCredentialsEmbeddedInTheConfiguredUrl()
    {
        var settings = new DolibarrIntegrationSettings { Enabled = true, Url = "https://admin:hunter2@dolibarr.example.com/erp/", Token = SecretToken };
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        var logger = new Mock<ILogger>();
        var messages = CaptureInformation(logger);

        await new DolibarrHttpClient(new HttpClient(handler), settings, logger.Object)
            .NotifyOrderCompletedAsync(new OrderCompletedRequest { OrderId = 1001 });

        messages.Should().OnlyContain(message => !message.Contains("hunter2") && !message.Contains("admin:"));
        messages[0].Should().Contain("target=https://dolibarr.example.com:443");
    }

    [Test]
    public async Task ItLogsAPendingTransfersCallAndFailsLoudlyOnANonSuccessStatus()
    {
        var okHandler = new FakeHttpMessageHandler();
        okHandler.EnqueueResponse(HttpStatusCode.OK, "{\"count\":0,\"transfers\":[]}");
        var okLogger = new Mock<ILogger>();
        var messages = CaptureInformation(okLogger);

        await CreateClient(okHandler, okLogger).GetPendingTransfersAsync(limit: 10, warehouseId: 3);

        messages.Should().Contain(message => message.Contains("API call started") && message.Contains("limit=10") && message.Contains("warehouseId=3"));
        messages.Should().Contain(message => message.Contains("pending transfers received") && message.Contains("count=0"));

        var failingHandler = new FakeHttpMessageHandler();
        failingHandler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");
        var failingLogger = new Mock<ILogger>();

        Func<Task> act = () => CreateClient(failingHandler, failingLogger).GetPendingTransfersAsync();

        await act.Should().ThrowAsync<HttpRequestException>();
        failingLogger.Verify(l => l.ErrorAsync(
            It.Is<string>(message => message.Contains(DolibarrIntegrationDefaults.PendingTransfersPath) && message.Contains("500")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
    }

    [Test]
    public async Task ItThrowsRatherThanReturningNullWhenAStatusCallGetsA200WithANonJsonBody()
    {
        //e.g. a misconfigured URL landing on an HTML login page or a reverse-proxy default page instead
        //of the Dolibarr module - a 200 that is not actually a usable status response
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "<html><body>Not Found</body></html>");
        var client = CreateClient(handler);

        Func<Task> act = () => client.GetStatusAsync();

        (await act.Should().ThrowAsync<DolibarrApiException>()).Which.Reason.Should().Be(DolibarrApiFailureReason.RequestFailed);
    }

    [TestCase(HttpStatusCode.Unauthorized, DolibarrApiFailureReason.AuthenticationRejected)]
    [TestCase(HttpStatusCode.Forbidden, DolibarrApiFailureReason.AuthenticationRejected)]
    [TestCase(HttpStatusCode.NotFound, DolibarrApiFailureReason.EndpointNotFound)]
    [TestCase(HttpStatusCode.InternalServerError, DolibarrApiFailureReason.RequestFailed)]
    public async Task ItClassifiesAStatusCallFailureTheSameWayAsAnOutboundPush(
        HttpStatusCode statusCode, DolibarrApiFailureReason expectedReason)
    {
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(statusCode, "{\"error\":\"nope\"}");
        var client = CreateClient(handler);

        Func<Task> act = () => client.GetStatusAsync();

        (await act.Should().ThrowAsync<DolibarrApiException>()).Which.Reason.Should().Be(expectedReason);
    }

    [Test]
    public async Task ItClassifiesATimeoutSeparatelyFromAConnectionFailureOnAStatusCall()
    {
        var timeoutHandler = new FakeHttpMessageHandler();
        timeoutHandler.EnqueueException(new TaskCanceledException("timed out", new TimeoutException()));
        var timeoutClient = CreateClient(timeoutHandler);

        Func<Task> timeoutAct = () => timeoutClient.GetStatusAsync();
        (await timeoutAct.Should().ThrowAsync<DolibarrApiException>()).Which.Reason.Should().Be(DolibarrApiFailureReason.Timeout);

        var connectionHandler = new FakeHttpMessageHandler();
        connectionHandler.EnqueueException(new HttpRequestException("connection refused"));
        var connectionClient = CreateClient(connectionHandler);

        Func<Task> connectionAct = () => connectionClient.GetStatusAsync();
        (await connectionAct.Should().ThrowAsync<DolibarrApiException>()).Which.Reason.Should().Be(DolibarrApiFailureReason.ConnectionFailure);
    }

    [Test]
    public async Task ItNeverLeaksTheApiTokenOnAFailedStatusCall()
    {
        var logger = new Mock<ILogger>();
        var loggedText = new List<string>();
        logger.Setup(l => l.ErrorAsync(It.IsAny<string>(), It.IsAny<Exception>(), It.IsAny<Customer>()))
            .Callback<string, Exception, Customer>((message, _, _) => loggedText.Add(message))
            .Returns(Task.CompletedTask);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.Unauthorized, "{\"error\":\"bad token\"}");
        var client = CreateClient(handler, logger);

        Func<Task> act = () => client.GetStatusAsync();

        var exception = (await act.Should().ThrowAsync<DolibarrApiException>()).Which;

        loggedText.Should().NotBeEmpty();
        loggedText.Should().OnlyContain(text => !text.Contains(SecretToken));
        exception.Message.Should().NotContain(SecretToken);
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
