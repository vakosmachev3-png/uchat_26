using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using UChat.Protocol.Client;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using UChat.Security;
using UChat.Server.Realtime;
using UChat.Server.Storage;

namespace UChat.Tests.Server;

[Collection("Server")]
public class MediaAndReactionPipelineTests(UChatServerFactory factory) : IClassFixture<UChatServerFactory>
{
    private static readonly byte[] ValidPngBytes =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];

    private static readonly byte[] ValidPdfBytes =
        [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34, 0x0A, 0x25, 0xE2, 0xE3];

    private sealed record TestClient(HttpClient Http, ApiClient Api, string Username) : IDisposable
    {
        public void Dispose() => Http.Dispose();
    }

    private static string UniqueUser(string prefix) =>
        $"{prefix}_{Guid.NewGuid():N}"[..16];

    private async Task<TestClient> RegisterClientAsync(string prefix, CancellationToken ct)
    {
        var http = factory.CreateClient();
        var api = new ApiClient(http);
        var username = UniqueUser(prefix);
        await api.RegisterAsync(new RegisterRequest(username, "StrongPass!1"), ct);
        return new TestClient(http, api, username);
    }

    private HubConnection CreateHubConnection(string token) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, ApiRoutes.ChatHub), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();

    private static MultipartFormDataContent CreateFileForm(byte[] bytes, string fileName, string contentType)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "file", fileName);
        return form;
    }

    [Fact]
    public void GitIgnore_IgnoresDataUploadsDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, ".gitignore")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var lines = File.ReadAllLines(Path.Combine(dir!.FullName, ".gitignore"))
            .Select(l => l.Trim())
            .ToArray();

        Assert.Contains(lines, l => l is "/data/" or "data/" or "data/uploads/" or "/data/uploads/");
    }

    [Fact]
    public async Task Avatar_Upload_Fetch_Delete_And_SignalRBroadcast()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("avatar_a", ct);
        using var bob = await RegisterClientAsync("avatar_b", ct);

        var uploadedEventTcs = new TaskCompletionSource<UserAvatarUpdatedEvent>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var deletedEventTcs = new TaskCompletionSource<UserAvatarUpdatedEvent>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        await using var hub = CreateHubConnection(bob.Api.GetAccessToken()!);
        hub.On<UserAvatarUpdatedEvent>(SignalRMessageNotifier.UserAvatarUpdatedEventName, evt =>
        {
            if (!string.Equals(evt.Username, alice.Username, StringComparison.Ordinal))
                return;

            if (evt.AvatarUrl is not null)
                uploadedEventTcs.TrySetResult(evt);
            else
                deletedEventTcs.TrySetResult(evt);
        });
        await hub.StartAsync(ct);

        using var uploadStream = new MemoryStream(ValidPngBytes);
        var uploaded = await alice.Api.UploadAvatarAsync("face.png", "image/png", uploadStream, ct);

        Assert.StartsWith("/avatars/", uploaded.AvatarUrl, StringComparison.Ordinal);

        var storage = factory.Services.GetRequiredService<IFileStorageService>();
        var storedMirror = Path.Combine(storage.AvatarsDirectory, Path.GetFileName(uploaded.AvatarUrl));
        Assert.True(File.Exists(storedMirror));

        var broadcastUploaded = await uploadedEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(alice.Username, broadcastUploaded.Username);
        Assert.Equal(uploaded.AvatarUrl, broadcastUploaded.AvatarUrl);

        var profile = await bob.Api.GetUserProfileAsync(alice.Username, ct);
        Assert.Equal(uploaded.AvatarUrl, profile.AvatarUrl);

        using var fetchResponse = await bob.Http.GetAsync(uploaded.AvatarUrl, ct);
        Assert.Equal(HttpStatusCode.OK, fetchResponse.StatusCode);
        Assert.Equal("nosniff", fetchResponse.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(ValidPngBytes, await fetchResponse.Content.ReadAsByteArrayAsync(ct));

        await alice.Api.DeleteAvatarAsync(ct);

        var broadcastDeleted = await deletedEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(alice.Username, broadcastDeleted.Username);
        Assert.Null(broadcastDeleted.AvatarUrl);
        Assert.False(File.Exists(storedMirror));

        var clearedProfile = await bob.Api.GetUserProfileAsync(alice.Username, ct);
        Assert.Null(clearedProfile.AvatarUrl);
    }

    [Fact]
    public async Task Avatar_LegacyRouteAlias_WorksForUploadAndDelete()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("avatar_l", ct);

        using var form = CreateFileForm(ValidPngBytes, "photo.png", "image/png");
        using var uploadReq = new HttpRequestMessage(HttpMethod.Post, "/api/users/avatar") { Content = form };
        uploadReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", alice.Api.GetAccessToken());

        using var uploadRes = await alice.Http.SendAsync(uploadReq, ct);
        Assert.Equal(HttpStatusCode.OK, uploadRes.StatusCode);
        var body = await uploadRes.Content.ReadFromJsonAsync<AvatarResponse>(ct);
        Assert.NotNull(body);
        Assert.StartsWith("/avatars/", body.AvatarUrl, StringComparison.Ordinal);

        using var deleteReq = new HttpRequestMessage(HttpMethod.Delete, "/api/users/avatar");
        deleteReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", alice.Api.GetAccessToken());
        using var deleteRes = await alice.Http.SendAsync(deleteReq, ct);
        Assert.Equal(HttpStatusCode.NoContent, deleteRes.StatusCode);
    }

    [Fact]
    public async Task Avatar_RejectsInvalidOversizedAndUnauthenticatedRequests()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("avatar_v", ct);

        using (var unauthForm = CreateFileForm(ValidPngBytes, "a.png", "image/png"))
        using (var unauthReq = new HttpRequestMessage(HttpMethod.Post, "/api/users/avatar") { Content = unauthForm })
        using (var unauthRes = await alice.Http.SendAsync(unauthReq, ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthRes.StatusCode);
        }

        using (var unauthDelRes = await alice.Http.DeleteAsync("/api/users/avatar", ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthDelRes.StatusCode);
        }

        using (var spoofedStream = new MemoryStream(Encoding.UTF8.GetBytes("not a png")))
        {
            var spoofEx = await Assert.ThrowsAsync<ApiException>(() =>
                alice.Api.UploadAvatarAsync("fake.png", "image/png", spoofedStream, ct));
            Assert.Equal(HttpStatusCode.BadRequest, spoofEx.StatusCode);
        }

        var oversized = new byte[FileValidator.MaxAvatarSizeBytes + 64];
        Array.Copy(ValidPngBytes, oversized, ValidPngBytes.Length);
        using (var oversizedStream = new MemoryStream(oversized))
        {
            var sizeEx = await Assert.ThrowsAsync<ApiException>(() =>
                alice.Api.UploadAvatarAsync("huge.png", "image/png", oversizedStream, ct));
            Assert.Equal(HttpStatusCode.BadRequest, sizeEx.StatusCode);
            Assert.Equal("file_too_large", sizeEx.Code);
        }
    }

    [Fact]
    public async Task Attachments_Upload_DownloadHeaders_And_AttachmentOnlyAndTextMessages()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("att_a", ct);
        using var bob = await RegisterClientAsync("att_b", ct);
        using var eve = await RegisterClientAsync("att_e", ct);

        var expectedSha = Convert.ToHexStringLower(SHA256.HashData(ValidPdfBytes));
        using var pdfStream = new MemoryStream(ValidPdfBytes);
        var uploadedPdf = await alice.Api.UploadAttachmentAsync("report.pdf", "application/pdf", pdfStream, ct);

        Assert.Equal("report.pdf", uploadedPdf.FileName);
        Assert.Equal("application/pdf", uploadedPdf.ContentType);
        Assert.Equal(ValidPdfBytes.Length, uploadedPdf.Size);
        Assert.Equal(ApiRoutes.Attachment(uploadedPdf.Id), uploadedPdf.DownloadUrl);
        Assert.Equal(expectedSha, uploadedPdf.Sha256);

        var storage = factory.Services.GetRequiredService<IFileStorageService>();
        Assert.True(File.Exists(Path.Combine(storage.AttachmentsDirectory, uploadedPdf.Id.ToString("N"))));

        using (var unauthDownload = await alice.Http.GetAsync(ApiRoutes.Attachment(uploadedPdf.Id), ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthDownload.StatusCode);
        }

        using (var dlReq = new HttpRequestMessage(HttpMethod.Get, ApiRoutes.Attachment(uploadedPdf.Id)))
        {
            dlReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", alice.Api.GetAccessToken());
            using var dlRes = await alice.Http.SendAsync(dlReq, ct);
            Assert.Equal(HttpStatusCode.OK, dlRes.StatusCode);
            Assert.Equal("nosniff", dlRes.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("attachment", dlRes.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal(ValidPdfBytes, await dlRes.Content.ReadAsByteArrayAsync(ct));
        }

        var attachmentOnlyMsg = await alice.Api.SendMessageAsync(
            new SendMessageRequest(bob.Username, null, null, [uploadedPdf.Id]),
            ct);

        Assert.Null(attachmentOnlyMsg.Content);
        Assert.NotNull(attachmentOnlyMsg.Attachments);
        var attached = Assert.Single(attachmentOnlyMsg.Attachments);
        Assert.Equal(uploadedPdf.Id, attached.Id);

        var bobDownloaded = await bob.Api.DownloadAttachmentAsync(uploadedPdf.Id, ct);
        Assert.Equal(ValidPdfBytes, bobDownloaded);

        var eveEx = await Assert.ThrowsAsync<ApiException>(() =>
            eve.Api.DownloadAttachmentAsync(uploadedPdf.Id, ct));
        Assert.Equal(HttpStatusCode.NotFound, eveEx.StatusCode);

        using var pngStream = new MemoryStream(ValidPngBytes);
        var uploadedPng = await alice.Api.UploadAttachmentAsync("shot.png", "image/png", pngStream, ct);
        var textAndAttachmentMsg = await alice.Api.SendMessageAsync(
            new SendMessageRequest(bob.Username, null, "See image", [uploadedPng.Id]),
            ct);

        Assert.Equal("See image", textAndAttachmentMsg.Text);
        Assert.Single(textAndAttachmentMsg.Attachments ?? []);

        var history = await bob.Api.GetMessagesAsync(alice.Username, ct);
        Assert.Contains(history, m => m.Id == attachmentOnlyMsg.Id && m.Attachments?.Length == 1);
        Assert.Contains(history, m => m.Id == textAndAttachmentMsg.Id && m.Text == "See image" && m.Attachments?.Length == 1);
    }

    [Fact]
    public async Task Attachments_RejectsExecutableSpoofedOversizedAndUnauthenticated()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("att_v", ct);

        using (var unauthForm = CreateFileForm(ValidPdfBytes, "doc.pdf", "application/pdf"))
        using (var unauthReq = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.Attachments) { Content = unauthForm })
        using (var unauthRes = await alice.Http.SendAsync(unauthReq, ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthRes.StatusCode);
        }

        byte[] elfBytes = [0x7F, 0x45, 0x4C, 0x46, 0x02, 0x01, 0x01, 0x00];
        using (var elfStream = new MemoryStream(elfBytes))
        {
            var elfEx = await Assert.ThrowsAsync<ApiException>(() =>
                alice.Api.UploadAttachmentAsync("payload.bin", "application/octet-stream", elfStream, ct));
            Assert.Equal(HttpStatusCode.BadRequest, elfEx.StatusCode);
        }

        using (var spoofStream = new MemoryStream(Encoding.UTF8.GetBytes("plain text")))
        {
            var spoofEx = await Assert.ThrowsAsync<ApiException>(() =>
                alice.Api.UploadAttachmentAsync("fake.pdf", "application/pdf", spoofStream, ct));
            Assert.Equal(HttpStatusCode.BadRequest, spoofEx.StatusCode);
        }

        var oversized = new byte[UChat.Data.AttachmentStorage.MaxFileSizeBytes + 64];
        Array.Copy(ValidPdfBytes, oversized, ValidPdfBytes.Length);
        using (var oversizedStream = new MemoryStream(oversized))
        {
            var sizeEx = await Assert.ThrowsAsync<ApiException>(() =>
                alice.Api.UploadAttachmentAsync("huge.pdf", "application/pdf", oversizedStream, ct));
            Assert.Equal(HttpStatusCode.BadRequest, sizeEx.StatusCode);
            Assert.Equal("file_too_large", sizeEx.Code);
        }

        var missingAttachEx = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.SendMessageAsync(new SendMessageRequest(alice.Username, null, null, [Guid.NewGuid()]), ct));
        Assert.Equal(HttpStatusCode.BadRequest, missingAttachEx.StatusCode);
    }

    [Fact]
    public async Task Reactions_TogglePersistenceValidationAndSignalRBroadcast()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("react_a", ct);
        using var bob = await RegisterClientAsync("react_b", ct);
        using var eve = await RegisterClientAsync("react_e", ct);

        var msg = await alice.Api.SendMessageAsync(new SendMessageRequest(bob.Username, "React here"), ct);

        var singularEvents = new List<MessageReactionUpdatedEvent>();
        var pluralEvents = new List<MessageReactionUpdatedEvent>();
        var firstEventTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var removeEventTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var hub = CreateHubConnection(alice.Api.GetAccessToken()!);
        hub.On<MessageReactionUpdatedEvent>(SignalREvents.MessageReactionUpdated, evt =>
        {
            lock (singularEvents)
                singularEvents.Add(evt);
        });
        hub.On<MessageReactionUpdatedEvent>(SignalRMessageNotifier.MessageReactionsUpdatedEventName, evt =>
        {
            lock (pluralEvents)
                pluralEvents.Add(evt);

            if (evt.Added && evt.Username == bob.Username)
                firstEventTcs.TrySetResult();
            else if (!evt.Added && evt.Username == bob.Username)
                removeEventTcs.TrySetResult();
        });
        await hub.StartAsync(ct);

        var added = await bob.Api.ToggleReactionAsync(msg.Id, new ToggleMessageReactionRequest("👍"), ct);
        Assert.True(added.Added);
        Assert.Equal(1, added.Count);
        Assert.Equal(bob.Username, added.Username);
        Assert.Equal("👍", added.Emoji);

        await firstEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        var afterAdd = await bob.Api.GetMessagesAsync(alice.Username, ct);
        var persisted = Assert.Single(afterAdd, m => m.Id == msg.Id);
        var reaction = Assert.Single(persisted.Reactions ?? []);
        Assert.Equal("👍", reaction.Emoji);
        Assert.Equal(1, reaction.Count);
        Assert.True(reaction.ReactedByMe);

        var removed = await bob.Api.ToggleReactionAsync(msg.Id, new ToggleMessageReactionRequest("👍"), ct);
        Assert.False(removed.Added);
        Assert.Equal(0, removed.Count);

        await removeEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        Assert.Equal(2, singularEvents.Count);
        Assert.Equal(2, pluralEvents.Count);

        var missingEx = await Assert.ThrowsAsync<ApiException>(() =>
            bob.Api.ToggleReactionAsync(Guid.NewGuid(), new ToggleMessageReactionRequest("👍"), ct));
        Assert.Equal(HttpStatusCode.NotFound, missingEx.StatusCode);

        var emptyEmojiEx = await Assert.ThrowsAsync<ApiException>(() =>
            bob.Api.ToggleReactionAsync(msg.Id, new ToggleMessageReactionRequest("   "), ct));
        Assert.Equal(HttpStatusCode.BadRequest, emptyEmojiEx.StatusCode);

        var eveEx = await Assert.ThrowsAsync<ApiException>(() =>
            eve.Api.ToggleReactionAsync(msg.Id, new ToggleMessageReactionRequest("👍"), ct));
        Assert.Equal(HttpStatusCode.Forbidden, eveEx.StatusCode);

        using var unauthRes = await alice.Http.PostAsJsonAsync(
            ApiRoutes.MessageReactions(msg.Id),
            new ToggleMessageReactionRequest("👍"),
            ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthRes.StatusCode);
    }
}
