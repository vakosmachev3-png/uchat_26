using System.Net;
using System.Text;
using System.Text.Json;

namespace UChat.Tests.Protocol;

internal sealed class StubHttpMessageHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    public int CallCount { get; private set; }
    public HttpMethod? LastMethod { get; private set; }
    public Uri? LastRequestUri { get; private set; }
    public string? LastAuthHeader { get; private set; }
    public string? LastBody { get; private set; }
    public CancellationToken LastCancellationToken { get; private set; }

    public void Reset()
    {
        CallCount = 0;
        LastMethod = null;
        LastRequestUri = null;
        LastAuthHeader = null;
        LastBody = null;
        LastCancellationToken = default;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        CallCount++;
        LastMethod = request.Method;
        LastRequestUri = request.RequestUri;
        LastAuthHeader = request.Headers.Authorization?.ToString();
        LastCancellationToken = cancellationToken;
        LastBody = request.Content is not null
            ? await request.Content.ReadAsStringAsync(cancellationToken)
            : null;

        return await handler(request, cancellationToken);
    }

    public static HttpResponseMessage JsonResponse(object payload, HttpStatusCode status = HttpStatusCode.OK) =>
        RawResponse(JsonSerializer.Serialize(payload, WebJson), "application/json", status);

    public static HttpResponseMessage RawResponse(
        string content,
        string mediaType = "application/json",
        HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(content, Encoding.UTF8, mediaType)
        };

    public static HttpResponseMessage EmptyResponse(HttpStatusCode status) => new(status);
}