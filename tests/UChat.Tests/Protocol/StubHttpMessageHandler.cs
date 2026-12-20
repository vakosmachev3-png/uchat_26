using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace UChat.Tests.Protocol;

internal sealed record CapturedMultipartPart(
    string? Name,
    string? FileName,
    string? ContentType,
    byte[] Bytes);

internal sealed class StubHttpMessageHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    public int CallCount { get; private set; }
    public HttpMethod? LastMethod { get; private set; }
    public Uri? LastRequestUri { get; private set; }
    public string? LastAuthHeader { get; private set; }
    public string? LastContentType { get; private set; }
    public string? LastBody { get; private set; }
    public IReadOnlyList<CapturedMultipartPart> LastMultipartParts { get; private set; } = [];
    public CancellationToken LastCancellationToken { get; private set; }

    public void Reset()
    {
        CallCount = 0;
        LastMethod = null;
        LastRequestUri = null;
        LastAuthHeader = null;
        LastContentType = null;
        LastBody = null;
        LastMultipartParts = [];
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
        LastContentType = request.Content?.Headers.ContentType?.MediaType;
        LastCancellationToken = cancellationToken;

        if (request.Content is MultipartFormDataContent multipart)
        {
            var parts = new List<CapturedMultipartPart>();
            foreach (var part in multipart)
            {
                var disposition = part.Headers.ContentDisposition;
                var name = disposition?.Name?.Trim('"');
                var fileName = disposition?.FileNameStar ?? disposition?.FileName?.Trim('"');
                var contentType = part.Headers.ContentType?.MediaType;
                var bytes = await part.ReadAsByteArrayAsync(cancellationToken);
                parts.Add(new CapturedMultipartPart(name, fileName, contentType, bytes));
            }

            LastMultipartParts = parts;
            LastBody = null;
        }
        else
        {
            LastMultipartParts = [];
            LastBody = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : null;
        }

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

    public static HttpResponseMessage BytesResponse(
        byte[] content,
        string mediaType = "application/octet-stream",
        HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = new ByteArrayContent(content);
        body.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return new HttpResponseMessage(status) { Content = body };
    }

    public static HttpResponseMessage EmptyResponse(HttpStatusCode status) => new(status);
}
