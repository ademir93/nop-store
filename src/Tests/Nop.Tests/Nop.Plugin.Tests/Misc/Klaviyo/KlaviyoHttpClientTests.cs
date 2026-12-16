using System.Net;
using FluentAssertions;
using Moq;
using Nop.Plugin.Misc.Klaviyo;
using Nop.Plugin.Misc.Klaviyo.Services;
using Nop.Services.Logging;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.Klaviyo;

[TestFixture]
public class KlaviyoHttpClientTests
{
    private const string PrivateKey = "pk_secret_for_tests";

    private sealed class Handler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _responses = new();

        public List<(HttpRequestMessage request, string body)> Requests { get; } = [];

        public void Enqueue(HttpStatusCode status, string content = null, Action<HttpResponseMessage> configure = null)
        {
            _responses.Enqueue(() =>
            {
                var response = new HttpResponseMessage(status) { Content = new StringContent(content ?? string.Empty) };
                configure?.Invoke(response);
                return response;
            });
        }

        public void EnqueueException(Exception exception) => _responses.Enqueue(() => throw exception);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request, body));

            return _responses.Count > 0 ? _responses.Dequeue()() : new HttpResponseMessage(HttpStatusCode.Accepted);
        }
    }

    private static (KlaviyoHttpClient client, Handler handler, List<TimeSpan> delays, Mock<ILogger> logger) Create(string key = PrivateKey)
    {
        var handler = new Handler();
        var logger = new Mock<ILogger>();
        var delays = new List<TimeSpan>();
        var client = new KlaviyoHttpClient(new HttpClient(handler), new KlaviyoSettings { PrivateApiKey = key }, logger.Object)
        {
            Delay = delay =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            }
        };

        return (client, handler, delays, logger);
    }

    [Test]
    public async Task ItSendsTheKlaviyoAuthRevisionAndJsonApiHeaders()
    {
        var (client, handler, _, _) = Create();

        var result = await client.PostAsync("events", new { data = new { type = "event" } });

        result.Success.Should().BeTrue();
        var (request, body) = handler.Requests.Single();
        request.RequestUri!.ToString().Should().Be("https://a.klaviyo.com/api/events");
        request.Headers.Authorization!.Scheme.Should().Be("Klaviyo-API-Key");
        request.Headers.Authorization.Parameter.Should().Be(PrivateKey);
        request.Headers.GetValues("revision").Single().Should().Be(KlaviyoDefaults.ApiRevision);
        request.Content!.Headers.ContentType!.MediaType.Should().Be("application/vnd.api+json");
        body.Should().Be("{\"data\":{\"type\":\"event\"}}");
    }

    [Test]
    public async Task ItDoesNotCallKlaviyoWithoutAKey()
    {
        var (client, handler, _, _) = Create(key: "");

        var result = await client.PostAsync("events", new { });

        result.Success.Should().BeFalse();
        handler.Requests.Should().BeEmpty();
    }

    [Test]
    public async Task ItWaitsForRetryAfterOnA429AndThenSucceeds()
    {
        var (client, handler, delays, _) = Create();
        handler.Enqueue(HttpStatusCode.TooManyRequests, configure: response => response.Headers.Add("Retry-After", "3"));
        handler.Enqueue(HttpStatusCode.Accepted);

        var result = await client.PostAsync("events", new { });

        result.Success.Should().BeTrue();
        handler.Requests.Should().HaveCount(2);
        delays.Should().Equal(TimeSpan.FromSeconds(3));
    }

    [Test]
    public async Task ItCapsAVeryLongRetryAfter()
    {
        var (client, handler, delays, _) = Create();
        handler.Enqueue(HttpStatusCode.TooManyRequests, configure: response => response.Headers.Add("Retry-After", "600"));
        handler.Enqueue(HttpStatusCode.Accepted);

        await client.PostAsync("events", new { });

        delays.Should().Equal(KlaviyoDefaults.MaxRetryDelay);
    }

    [Test]
    public async Task ItGivesUpAfterTheRetryLimitWithoutThrowing()
    {
        var (client, handler, _, _) = Create();
        for (var i = 0; i <= KlaviyoDefaults.MaxRetries; i++)
            handler.Enqueue(HttpStatusCode.ServiceUnavailable);

        var result = await client.PostAsync("events", new { });

        result.Success.Should().BeFalse();
        result.StatusCode.Should().Be(503);
        handler.Requests.Should().HaveCount(KlaviyoDefaults.MaxRetries + 1);
    }

    [Test]
    public async Task ItReturnsTheKlaviyoErrorForA400WithoutRetrying()
    {
        var (client, handler, _, logger) = Create();
        handler.Enqueue(HttpStatusCode.BadRequest, "{\"errors\":[{\"status\":400,\"code\":\"invalid\",\"title\":\"Invalid input.\",\"detail\":\"Invalid phone number format\"}]}");

        var result = await client.PostAsync("events", new { });

        result.Success.Should().BeFalse();
        result.Error.Should().Be("Invalid input.: Invalid phone number format");
        handler.Requests.Should().HaveCount(1);
        logger.Verify(l => l.WarningAsync(It.Is<string>(m => m.Contains("Invalid phone number format")), null, null), Times.Once);
    }

    [Test]
    public async Task ItSurvivesANetworkFailure()
    {
        var (client, handler, _, _) = Create();
        for (var i = 0; i <= KlaviyoDefaults.MaxRetries; i++)
            handler.EnqueueException(new HttpRequestException("connection refused"));

        var result = await client.PostAsync("events", new { });

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("connection refused");
    }

    [Test]
    public async Task ItDoesNotRetryATimeoutAndSkipsLaterCallsInTheSameRequest()
    {
        var (client, handler, _, _) = Create();
        handler.EnqueueException(new TaskCanceledException("timed out"));

        var first = await client.PostAsync("events", new { });
        var second = await client.PostAsync("events", new { });

        first.Success.Should().BeFalse();
        second.Success.Should().BeFalse();
        handler.Requests.Should().HaveCount(1);
    }

    [Test]
    public async Task ItNeverPutsThePrivateKeyInALogEntry()
    {
        var (client, handler, _, logger) = Create();
        handler.Enqueue(HttpStatusCode.Unauthorized, "{\"errors\":[{\"title\":\"Authentication failed.\"}]}");

        await client.PostAsync("events", new { });

        logger.Invocations.SelectMany(invocation => invocation.Arguments).OfType<string>()
            .Should().NotContain(argument => argument.Contains(PrivateKey));
    }

    [Test]
    public async Task ItReadsThePublicKeyFromTheAccount()
    {
        var (client, handler, _, _) = Create(key: null);
        handler.Enqueue(HttpStatusCode.OK, "{\"data\":[{\"type\":\"account\",\"id\":\"A1\",\"attributes\":{\"public_api_key\":\"AbC123\"}}]}");

        var (publicKey, error) = await client.GetPublicApiKeyAsync("pk_new");

        error.Should().BeNull();
        publicKey.Should().Be("AbC123");
        handler.Requests.Single().request.Headers.Authorization!.Parameter.Should().Be("pk_new");
    }

    [Test]
    public async Task ItFollowsListPagination()
    {
        var (client, handler, _, _) = Create();
        handler.Enqueue(HttpStatusCode.OK, "{\"data\":[{\"id\":\"L2\",\"attributes\":{\"name\":\"Zimska\"}}],\"links\":{\"next\":\"https://a.klaviyo.com/api/lists?page%5Bcursor%5D=abc\"}}");
        handler.Enqueue(HttpStatusCode.OK, "{\"data\":[{\"id\":\"L1\",\"attributes\":{\"name\":\"Newsletter\"}}],\"links\":{\"next\":null}}");

        var (lists, error) = await client.GetListsAsync();

        error.Should().BeNull();
        lists.Select(list => list.id).Should().Equal("L1", "L2");
        handler.Requests.Should().HaveCount(2);
    }
}
