using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UChat.Data;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using UChat.Server.Auth;
using UChat.Server.Contracts;
using UChat.Server.Realtime;
using UChat.Server.Storage;

namespace UChat.Server.Controllers;

[ApiController]
public sealed class UsersController(
    IUserRepository users,
    ICurrentUser currentUser,
    IFileStorageService fileStorage,
    IMessageNotifier notifier) : ControllerBase
{
    [HttpGet(ApiRoutes.Users)]
    public async Task<IActionResult> ListAsync(CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var allUsers = await users.GetAllUsersAsync(ct);
        var result = allUsers
            .Where(u => u.Id != userId)
            .OrderBy(u => u.Username, StringComparer.Ordinal)
            .Select(u => new UserDto(u.Username, u.DisplayName, u.AvatarUrl))
            .ToArray();

        return Ok(result);
    }

    [HttpGet($"{ApiRoutes.Users}/{{username}}/profile")]
    public async Task<IActionResult> GetProfileAsync(string username, CancellationToken ct)
    {
        if (currentUser.UserId is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var targetName = username?.Trim();
        if (string.IsNullOrWhiteSpace(targetName))
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Username is required.");
        }

        var account = await users.FindAccountByNameAsync(targetName, ct);
        if (account is null)
        {
            return ApiErrorResults.NotFound(
                "user_not_found",
                "User was not found.");
        }

        return Ok(new UserProfileDto(
            account.Username,
            account.DisplayName,
            string.IsNullOrWhiteSpace(account.Email) ? null : account.Email,
            account.Bio,
            account.AvatarColor,
            account.AvatarUrl));
    }

    [HttpPut(ApiRoutes.MyProfile)]
    public async Task<IActionResult> UpdateMyProfileAsync(
        [FromBody] UpdateProfileRequest request,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var existing = await users.FindAccountByIdAsync(userId, ct);
        if (existing is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        StoredAccount? updated;
        try
        {
            updated = await users.UpdateProfileAsync(
                userId,
                request.Username,
                request.DisplayName,
                request.Email,
                request.Bio,
                request.AvatarColor,
                ct);
        }
        catch (InvalidOperationException ex)
        {
            return ApiErrorResults.Conflict("profile_conflict", ex.Message);
        }

        if (updated is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        var profileDto = new UserProfileDto(
            updated.Username,
            updated.DisplayName,
            string.IsNullOrWhiteSpace(updated.Email) ? null : updated.Email,
            updated.Bio,
            updated.AvatarColor,
            updated.AvatarUrl);

        await notifier.NotifyUserProfileUpdatedAsync(existing.Username, profileDto, ct);

        return Ok(profileDto);
    }

    [HttpPost(ApiRoutes.UserSearch)]
    public async Task<IActionResult> SearchAsync(
        [FromBody] UserSearchRequest request,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var matches = await users.SearchUsersAsync(request.Query ?? string.Empty, userId, ct);
        var result = matches
            .Select(u => new UserDto(u.Username, u.DisplayName, u.AvatarUrl))
            .ToArray();

        return Ok(result);
    }

    [HttpGet(ApiRoutes.MyPinnedUsers)]
    public async Task<IActionResult> GetPinnedUsersAsync(CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var pinned = await users.GetPinnedUsersAsync(userId, ct);
        return Ok(new PinnedUsersResponse(pinned.Select(u => u.Username).ToArray()));
    }

    [HttpPut(ApiRoutes.MyPinnedUsers)]
    public async Task<IActionResult> UpdatePinnedUsersAsync(
        [FromBody] UpdatePinnedUsersRequest request,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var pinnedIds = new List<Guid>();
        foreach (var rawName in request.Usernames ?? [])
        {
            var name = rawName?.Trim();
            if (string.IsNullOrWhiteSpace(name)) continue;

            var target = await users.FindAccountByNameAsync(name, ct);
            if (target is not null && target.Id != userId && !pinnedIds.Contains(target.Id))
                pinnedIds.Add(target.Id);
        }

        await users.SetPinnedUsersAsync(userId, pinnedIds, ct);
        var saved = await users.GetPinnedUsersAsync(userId, ct);
        return Ok(new PinnedUsersResponse(saved.Select(u => u.Username).ToArray()));
    }

    [HttpPost(ApiRoutes.MyAvatar)]
    [HttpPost("/api/users/avatar")]
    [DisableRequestSizeLimit]
    public async Task<IActionResult> UploadAvatarAsync(
        IFormFile? file,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var account = await users.FindAccountByIdAsync(userId, ct);
        if (account is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        if (file is null)
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "An avatar file is required.");
        }

        await using var stream = file.OpenReadStream();
        var result = await fileStorage.SaveAvatarAsync(
            userId,
            stream,
            file.FileName,
            file.ContentType,
            file.Length,
            account.AvatarUrl,
            ct);

        if (!result.Succeeded || result.AvatarUrl is null)
        {
            if (result.ErrorCode == "user_not_found")
            {
                return ApiErrorResults.Unauthorized(
                    "unauthorized",
                    result.ErrorMessage ?? "Authenticated account no longer exists.");
            }

            return ApiErrorResults.BadRequest(
                result.ErrorCode ?? "invalid_file",
                result.ErrorMessage ?? "Invalid avatar file.");
        }

        await notifier.NotifyUserAvatarUpdatedAsync(
            new UserAvatarUpdatedEvent(account.Username, result.AvatarUrl),
            ct);

        return Ok(new AvatarResponse(result.AvatarUrl));
    }

    [HttpDelete(ApiRoutes.MyAvatar)]
    [HttpDelete("/api/users/avatar")]
    public async Task<IActionResult> DeleteAvatarAsync(CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var account = await users.FindAccountByIdAsync(userId, ct);
        if (account is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        await fileStorage.DeleteAvatarAsync(userId, account.AvatarUrl, ct);

        await notifier.NotifyUserAvatarUpdatedAsync(
            new UserAvatarUpdatedEvent(account.Username, null),
            ct);

        return NoContent();
    }

    [HttpGet("/avatars/{fileName}")]
    public IActionResult GetAvatar(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return ApiErrorResults.NotFound("avatar_not_found", "Avatar was not found.");
        }

        var download = fileStorage.OpenAvatar($"/avatars/{fileName}");
        if (download is null)
        {
            return ApiErrorResults.NotFound("avatar_not_found", "Avatar was not found.");
        }

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(download.Content, download.ContentType);
    }
}
