using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using UChat.Protocol.Client;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;

namespace UChat.Tests.Server;

[Collection("Server")]
public sealed class IdorProtectionAuditTests(UChatServerFactory factory) : IClassFixture<UChatServerFactory>
{
    private const string SecretPdfMarker = "TOP_SECRET_ATTACHMENT_MARKER_79";

    private static readonly byte[] ValidPdfBytes = Encoding.ASCII.GetBytes(
        $"%PDF-1.4\n%{SecretPdfMarker}\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n");

    private static readonly byte[] ValidPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a8b8AAAAASUVORK5CYII=");

    private sealed record TestClient(HttpClient Http, ApiClient Api, string Username, string? Email) : IDisposable
    {
        public void Dispose() => Http.Dispose();
    }

    private static string UniqueUser(string prefix) =>
        $"{prefix}_{Guid.NewGuid():N}"[..16];

    private async Task<TestClient> RegisterClientAsync(string prefix, CancellationToken ct, bool withEmail = false)
    {
        var http = factory.CreateClient();
        var api = new ApiClient(http);
        var username = UniqueUser(prefix);
        var email = withEmail ? $"{username}@example.com" : null;
        await api.RegisterAsync(new RegisterRequest(username, "StrongPass!1", email), ct);
        return new TestClient(http, api, username, email);
    }

    private async Task<HttpResponseMessage> SendAuthedAsync(
        HttpClient http,
        HttpMethod method,
        string url,
        string? token,
        object? jsonBody = null,
        string? acceptHeader = null,
        CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(method, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (acceptHeader is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept", acceptHeader);
        }

        if (jsonBody is not null)
        {
            request.Content = JsonContent.Create(jsonBody);
        }

        return await http.SendAsync(request, ct);
    }

    private async Task<Guid> CreateRoomAsync(
        TestClient owner,
        string name,
        bool isPublic,
        CancellationToken ct)
    {
        using var response = await SendAuthedAsync(
            owner.Http,
            HttpMethod.Post,
            ApiRoutes.Rooms,
            owner.Api.GetAccessToken(),
            new CreateRoomRequest(name, "IDOR audit room", isPublic),
            ct: ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (string.Equals(prop.Name, "id", StringComparison.OrdinalIgnoreCase))
            {
                return prop.Value.GetGuid();
            }
        }

        throw new InvalidOperationException($"Room creation response did not include an id: {json}");
    }

    [Fact]
    public async Task RoomHistory_BlocksUnauthenticatedNonMembersAndRemovedMembersWithoutLeak()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("idor_ha", ct);
        using var bob = await RegisterClientAsync("idor_hb", ct);
        using var eve = await RegisterClientAsync("idor_he", ct);

        const string secretPrivateText = "PRIVATE_ROOM_SECRET_HISTORY_991";
        const string secretPublicText = "PUBLIC_ROOM_UNJOINED_SECRET_992";

        await alice.Api.AddContactAsync(new AddContactRequest(bob.Username), ct);

        var privateRoomId = await CreateRoomAsync(alice, "Private Audit Room", isPublic: false, ct);
        var publicRoomId = await CreateRoomAsync(alice, "Public Audit Room", isPublic: true, ct);

        using (var inviteBob = await SendAuthedAsync(
            alice.Http,
            HttpMethod.Post,
            $"{ApiRoutes.Rooms}/{privateRoomId}/members",
            alice.Api.GetAccessToken(),
            new AddRoomMemberRequest(bob.Username),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.OK, inviteBob.StatusCode);
        }

        await alice.Api.SendMessageAsync(new SendMessageRequest(null, privateRoomId, secretPrivateText, null), ct);
        await alice.Api.SendMessageAsync(new SendMessageRequest(null, publicRoomId, secretPublicText, null), ct);

        var privateHistoryUrl = $"{ApiRoutes.Rooms}/{privateRoomId}/messages";
        var publicHistoryUrl = $"{ApiRoutes.Rooms}/{publicRoomId}/messages";

        // No token & invalid token -> 401 without leak
        using (var noAuth = await SendAuthedAsync(eve.Http, HttpMethod.Get, privateHistoryUrl, token: null, ct: ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noAuth.StatusCode);
            Assert.DoesNotContain(secretPrivateText, await noAuth.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        using (var badAuth = await SendAuthedAsync(eve.Http, HttpMethod.Get, privateHistoryUrl, token: "forged-token", ct: ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, badAuth.StatusCode);
            Assert.DoesNotContain(secretPrivateText, await badAuth.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        // Non-member on private room -> 403 without leak
        using (var evePrivate = await SendAuthedAsync(eve.Http, HttpMethod.Get, privateHistoryUrl, eve.Api.GetAccessToken(), ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, evePrivate.StatusCode);
            Assert.DoesNotContain(secretPrivateText, await evePrivate.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        // Non-member on public room before joining -> 403 without leak
        using (var evePublic = await SendAuthedAsync(eve.Http, HttpMethod.Get, publicHistoryUrl, eve.Api.GetAccessToken(), ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, evePublic.StatusCode);
            Assert.DoesNotContain(secretPublicText, await evePublic.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        // Active member can read
        using (var bobBeforeRemoval = await SendAuthedAsync(bob.Http, HttpMethod.Get, privateHistoryUrl, bob.Api.GetAccessToken(), ct: ct))
        {
            Assert.Equal(HttpStatusCode.OK, bobBeforeRemoval.StatusCode);
            Assert.Contains(secretPrivateText, await bobBeforeRemoval.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        // After removal, former member loses access immediately -> 403 without leak
        using (var removeBob = await SendAuthedAsync(
            alice.Http,
            HttpMethod.Delete,
            $"{ApiRoutes.Rooms}/{privateRoomId}/members/{bob.Username}",
            alice.Api.GetAccessToken(),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, removeBob.StatusCode);
        }

        using (var bobAfterRemoval = await SendAuthedAsync(bob.Http, HttpMethod.Get, privateHistoryUrl, bob.Api.GetAccessToken(), ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, bobAfterRemoval.StatusCode);
            Assert.DoesNotContain(secretPrivateText, await bobAfterRemoval.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task RoomInvitesAndMembership_EnforceAuthMembershipAndContactsPolicy()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("idor_ia", ct);
        using var bob = await RegisterClientAsync("idor_ib", ct);
        using var eve = await RegisterClientAsync("idor_ie", ct);
        using var frank = await RegisterClientAsync("idor_if", ct);

        await alice.Api.AddContactAsync(new AddContactRequest(bob.Username), ct);
        await eve.Api.AddContactAsync(new AddContactRequest(frank.Username), ct);

        var privateRoomId = await CreateRoomAsync(alice, "Invite Guard Room", isPublic: false, ct);
        var inviteUrl = $"{ApiRoutes.Rooms}/{privateRoomId}/members";

        // Unauthenticated invite -> 401
        using (var unauthInvite = await SendAuthedAsync(
            eve.Http,
            HttpMethod.Post,
            inviteUrl,
            token: null,
            new AddRoomMemberRequest(frank.Username),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthInvite.StatusCode);
        }

        // Non-member trying to invite their own contact into Alice's room -> 403
        using (var outsiderInvite = await SendAuthedAsync(
            eve.Http,
            HttpMethod.Post,
            inviteUrl,
            eve.Api.GetAccessToken(),
            new AddRoomMemberRequest(frank.Username),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, outsiderInvite.StatusCode);
        }

        // Member trying to invite someone who is NOT in their contacts -> 403
        using (var nonContactInvite = await SendAuthedAsync(
            alice.Http,
            HttpMethod.Post,
            inviteUrl,
            alice.Api.GetAccessToken(),
            new AddRoomMemberRequest(eve.Username),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, nonContactInvite.StatusCode);
        }

        // Non-member cannot read private room metadata or self-join -> 403
        using (var readPrivateRoom = await SendAuthedAsync(
            eve.Http,
            HttpMethod.Get,
            $"{ApiRoutes.Rooms}/{privateRoomId}",
            eve.Api.GetAccessToken(),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, readPrivateRoom.StatusCode);
        }

        using (var joinPrivateRoom = await SendAuthedAsync(
            eve.Http,
            HttpMethod.Post,
            $"{ApiRoutes.Rooms}/{privateRoomId}/join",
            eve.Api.GetAccessToken(),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, joinPrivateRoom.StatusCode);
        }

        // Non-member cannot post messages into Alice's room -> 403
        var sendEx = await Assert.ThrowsAsync<ApiException>(() =>
            eve.Api.SendMessageAsync(new SendMessageRequest(null, privateRoomId, "Injected message", null), ct));
        Assert.Equal(HttpStatusCode.Forbidden, sendEx.StatusCode);

        // Owner invites contact Bob -> 200, then non-member Eve cannot remove Bob -> 403
        using (var validInvite = await SendAuthedAsync(
            alice.Http,
            HttpMethod.Post,
            inviteUrl,
            alice.Api.GetAccessToken(),
            new AddRoomMemberRequest(bob.Username),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.OK, validInvite.StatusCode);
        }

        using (var outsiderRemove = await SendAuthedAsync(
            eve.Http,
            HttpMethod.Delete,
            $"{ApiRoutes.Rooms}/{privateRoomId}/members/{bob.Username}",
            eve.Api.GetAccessToken(),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, outsiderRemove.StatusCode);
        }

        // Verify Frank and Eve still have no access to the room
        using (var frankHistory = await SendAuthedAsync(
            frank.Http,
            HttpMethod.Get,
            $"{ApiRoutes.Rooms}/{privateRoomId}/messages",
            frank.Api.GetAccessToken(),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, frankHistory.StatusCode);
        }
    }

    [Fact]
    public async Task RoomSearch_BlocksUnauthenticatedNonMembersWildcardProbesAndGlobalLeaks()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("idor_sa", ct);
        using var bob = await RegisterClientAsync("idor_sb", ct);
        using var eve = await RegisterClientAsync("idor_se", ct);

        const string secretToken = "SEARCH_SECRET_TOKEN_7942";

        await alice.Api.AddContactAsync(new AddContactRequest(bob.Username), ct);
        var roomId = await CreateRoomAsync(alice, "Search Audit Room", isPublic: false, ct);

        using (var inviteBob = await SendAuthedAsync(
            alice.Http,
            HttpMethod.Post,
            $"{ApiRoutes.Rooms}/{roomId}/members",
            alice.Api.GetAccessToken(),
            new AddRoomMemberRequest(bob.Username),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.OK, inviteBob.StatusCode);
        }

        await alice.Api.SendMessageAsync(new SendMessageRequest(null, roomId, $"Confidential {secretToken}", null), ct);

        var searchUrl = $"{ApiRoutes.Rooms}/{roomId}/messages/search?query={Uri.EscapeDataString(secretToken)}";
        var wildcardUrl = $"{ApiRoutes.Rooms}/{roomId}/messages/search?query=%25";

        // Unauthenticated search -> 401 without leak
        using (var unauthSearch = await SendAuthedAsync(eve.Http, HttpMethod.Get, searchUrl, token: null, ct: ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthSearch.StatusCode);
            Assert.DoesNotContain(secretToken, await unauthSearch.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        // Non-member search on room endpoint -> 403 without leak
        using (var eveRoomSearch = await SendAuthedAsync(eve.Http, HttpMethod.Get, searchUrl, eve.Api.GetAccessToken(), ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, eveRoomSearch.StatusCode);
            Assert.DoesNotContain(secretToken, await eveRoomSearch.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        // Non-member wildcard probe -> 403 without leak
        using (var eveWildcard = await SendAuthedAsync(eve.Http, HttpMethod.Get, wildcardUrl, eve.Api.GetAccessToken(), ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, eveWildcard.StatusCode);
            Assert.DoesNotContain(secretToken, await eveWildcard.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        // Non-member POST /api/messages/search targeting roomId -> 403 without leak
        using (var evePostRoomSearch = await SendAuthedAsync(
            eve.Http,
            HttpMethod.Post,
            ApiRoutes.MessageSearch,
            eve.Api.GetAccessToken(),
            new MessageSearchRequest(secretToken, RoomId: roomId),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, evePostRoomSearch.StatusCode);
            Assert.DoesNotContain(secretToken, await evePostRoomSearch.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        // Non-member global POST /api/messages/search -> 200 OK with empty results, zero leak
        using (var eveGlobalSearch = await SendAuthedAsync(
            eve.Http,
            HttpMethod.Post,
            ApiRoutes.MessageSearch,
            eve.Api.GetAccessToken(),
            new MessageSearchRequest(secretToken),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.OK, eveGlobalSearch.StatusCode);
            var body = await eveGlobalSearch.Content.ReadAsStringAsync(ct);
            Assert.DoesNotContain(secretToken, body, StringComparison.Ordinal);
        }

        // Remove Bob -> Bob can no longer search the room (403, no leak)
        using (var removeBob = await SendAuthedAsync(
            alice.Http,
            HttpMethod.Delete,
            $"{ApiRoutes.Rooms}/{roomId}/members/{bob.Username}",
            alice.Api.GetAccessToken(),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, removeBob.StatusCode);
        }

        using (var bobSearchAfterRemoval = await SendAuthedAsync(bob.Http, HttpMethod.Get, searchUrl, bob.Api.GetAccessToken(), ct: ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, bobSearchAfterRemoval.StatusCode);
            Assert.DoesNotContain(secretToken, await bobSearchAfterRemoval.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Attachments_BlockUnauthorizedCrossUserAccessHijackAndHeaderBypass()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("idor_aa", ct);
        using var bob = await RegisterClientAsync("idor_ab", ct);
        using var eve = await RegisterClientAsync("idor_ae", ct);

        await alice.Api.AddContactAsync(new AddContactRequest(bob.Username), ct);
        var roomId = await CreateRoomAsync(alice, "Attachment Audit Room", isPublic: false, ct);

        using (var inviteBob = await SendAuthedAsync(
            alice.Http,
            HttpMethod.Post,
            $"{ApiRoutes.Rooms}/{roomId}/members",
            alice.Api.GetAccessToken(),
            new AddRoomMemberRequest(bob.Username),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.OK, inviteBob.StatusCode);
        }

        // 1. Unsent attachment belongs only to uploader
        using var pdfStream = new MemoryStream(ValidPdfBytes);
        var pdfAttachment = await alice.Api.UploadAttachmentAsync("confidential.pdf", "application/pdf", pdfStream, ct);
        var pdfUrl = ApiRoutes.Attachment(pdfAttachment.Id);

        using (var noAuth = await SendAuthedAsync(eve.Http, HttpMethod.Get, pdfUrl, token: null, ct: ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noAuth.StatusCode);
            Assert.DoesNotContain(SecretPdfMarker, await noAuth.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        using (var badAuth = await SendAuthedAsync(eve.Http, HttpMethod.Get, pdfUrl, token: "invalid-token", ct: ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, badAuth.StatusCode);
            Assert.DoesNotContain(SecretPdfMarker, await badAuth.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        using (var bobUnsent = await SendAuthedAsync(bob.Http, HttpMethod.Get, pdfUrl, bob.Api.GetAccessToken(), ct: ct))
        {
            Assert.True(bobUnsent.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);
            Assert.DoesNotContain(SecretPdfMarker, await bobUnsent.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        // Eve cannot hijack Alice's unsent attachment into Eve's own message
        var hijackEx = await Assert.ThrowsAsync<ApiException>(() =>
            eve.Api.SendMessageAsync(new SendMessageRequest(eve.Username, null, "Hijack attempt", [pdfAttachment.Id]), ct));
        Assert.Equal(HttpStatusCode.BadRequest, hijackEx.StatusCode);

        // 2. Attach PDF & PNG to Alice's private room
        await alice.Api.SendMessageAsync(new SendMessageRequest(null, roomId, "Room PDF", [pdfAttachment.Id]), ct);

        using var pngStream = new MemoryStream(ValidPngBytes);
        var pngAttachment = await alice.Api.UploadAttachmentAsync("preview.png", "image/png", pngStream, ct);
        await alice.Api.SendMessageAsync(new SendMessageRequest(null, roomId, "Room PNG", [pngAttachment.Id]), ct);

        // 3. Authorized download must ALWAYS enforce Content-Disposition: attachment & X-Content-Type-Options: nosniff,
        // even with inline query/header bypass attempts
        foreach (var candidateUrl in new[]
        {
            pdfUrl,
            $"{pdfUrl}?inline=true&disposition=inline",
            $"{ApiRoutes.Attachment(pngAttachment.Id)}?inline=1"
        })
        {
            using var response = await SendAuthedAsync(
                bob.Http,
                HttpMethod.Get,
                candidateUrl,
                bob.Api.GetAccessToken(),
                acceptHeader: "text/html,application/xhtml+xml,image/png,*/*",
                ct: ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.NotNull(response.Content.Headers.ContentDisposition);
            Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
            Assert.False(string.IsNullOrWhiteSpace(response.Content.Headers.ContentDisposition.FileName));
        }

        // 4. Non-member Eve cannot download room attachment (nor delete it), with zero bytes leaked
        using (var eveDownload = await SendAuthedAsync(
            eve.Http,
            HttpMethod.Get,
            $"{pdfUrl}?inline=true",
            eve.Api.GetAccessToken(),
            acceptHeader: "text/html,*/*",
            ct: ct))
        {
            Assert.True(eveDownload.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);
            Assert.DoesNotContain(SecretPdfMarker, await eveDownload.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        using (var eveDelete = await SendAuthedAsync(eve.Http, HttpMethod.Delete, pdfUrl, eve.Api.GetAccessToken(), ct: ct))
        {
            Assert.True(eveDelete.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);
        }

        // 5. Removing Bob from the room revokes attachment download access immediately
        using (var removeBob = await SendAuthedAsync(
            alice.Http,
            HttpMethod.Delete,
            $"{ApiRoutes.Rooms}/{roomId}/members/{bob.Username}",
            alice.Api.GetAccessToken(),
            ct: ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, removeBob.StatusCode);
        }

        using (var bobRevoked = await SendAuthedAsync(bob.Http, HttpMethod.Get, pdfUrl, bob.Api.GetAccessToken(), ct: ct))
        {
            Assert.True(bobRevoked.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);
            Assert.DoesNotContain(SecretPdfMarker, await bobRevoked.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }

        // 6. Uploader Alice still retains access
        using (var aliceDownload = await SendAuthedAsync(alice.Http, HttpMethod.Get, pdfUrl, alice.Api.GetAccessToken(), ct: ct))
        {
            Assert.Equal(HttpStatusCode.OK, aliceDownload.StatusCode);
            Assert.Equal(ValidPdfBytes, await aliceDownload.Content.ReadAsByteArrayAsync(ct));
        }
    }
}