using System.Net;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.DolibarrIntegration;

/// <summary>
/// Represents a fake HTTP transport that captures every outbound request and returns
/// pre-arranged (or default) responses, so a typed HTTP client can be tested without a real endpoint
/// </summary>
public class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responses = new();

    /// <summary>
    /// Gets the requests captured so far, in the order they were sent
    /// </summary>
    public IList<CapturedRequest> Requests { get; } = new List<CapturedRequest>();

    /// <summary>
    /// Arrange the next request to receive the given status code and (optional) JSON body
    /// </summary>
    public void EnqueueResponse(HttpStatusCode statusCode, string jsonContent = null)
    {
        _responses.Enqueue(_ => new HttpResponseMessage(statusCode)
        {
            Content = jsonContent is null ? null : new StringContent(jsonContent, System.Text.Encoding.UTF8, "application/json")
        });
    }

    /// <summary>
    /// Arrange the next request to fail as if the endpoint were unreachable
    /// </summary>
    public void EnqueueException(Exception exception)
    {
        _responses.Enqueue(_ => throw exception);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new CapturedRequest(request.Method, request.RequestUri, body));

        var respond = _responses.Count > 0 ? _responses.Dequeue() : _ => new HttpResponseMessage(HttpStatusCode.OK);

        return respond(request);
    }

    public record CapturedRequest(HttpMethod Method, Uri Uri, string Body);
}
