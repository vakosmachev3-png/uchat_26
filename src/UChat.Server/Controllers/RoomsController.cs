using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UChat.Data;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using UChat.Security;
using UChat.Server.Auth;
using UChat.Server.Contracts;
using UChat.Server.Realtime;

namespace UChat.Server.Controllers;

[ApiController]
public sealed class RoomsController(
    IUserRepository users,
    IRoomRepository rooms,
    IContactRepository contacts,
    IMessageRepository messages,
    IRoomAccessPolicy roomAccessPolicy,
    ISqlLikeEscaper likeEscaper,
    ICurrentUser currentUser,
    IMessageNotifier notifier) : ControllerBase
{
    private static RoomDto MapRoom(StoredRoom room)
    {
        var owner = room.Members.FirstOrDefault(m => m.Id == room.OwnerId);
        var createdBy = owner?.Username ?? string.Empty;
        var members = room.Members
            .Select(m => new RoomMemberDto(m.Username, m.Id == room.OwnerId ? "owner" : "member"))
            .ToArray();

        return new RoomDto(
            room.Id,
            room.Name,
            room.Description,
            createdBy,
            room.IsPublic,
            room.CreatedAt,
            members);
    }

    [HttpGet(ApiRoutes.Rooms)]
    public async Task<IActionResult> ListAsync(CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var list = await rooms.GetRoomsAsync(userId, ct);
        var dtos = list.Select(MapRoom).ToArray();

        return Ok(dtos);
    }

    [HttpPost(ApiRoutes.Rooms)]
    public async Task<IActionResult> CreateAsync(
        [FromBody] CreateRoomRequest request,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Room name is required.");
        }

        if (name.Length > SqliteChatRepository.MaxRoomNameLength)
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                $"Room name cannot exceed {SqliteChatRepository.MaxRoomNameLength} characters.");
        }

        var description = string.IsNullOrWhiteSpace(request.Description)
            ? null
            : request.Description.Trim();
        if (description is not null && description.Length > SqliteChatRepository.MaxRoomDescriptionLength)
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                $"Room description cannot exceed {SqliteChatRepository.MaxRoomDescriptionLength} characters.");
        }

        var creator = await users.FindAccountByIdAsync(userId, ct);
        if (creator is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        var created = await rooms.CreateRoomAsync(userId, name, description, request.IsPublic, ct);
        if (created is null)
        {
            return ApiErrorResults.BadRequest(
                "room_creation_failed",
                "Could not create room.");
        }

        var dto = MapRoom(created);
        await notifier.AddUserToRoomGroupAsync(creator.Username, created.Id, ct);
        await notifier.NotifyRoomCreatedOrUpdatedAsync(
            new RoomCreatedOrUpdatedEvent(dto),
            created.Members.Select(m => m.Username).ToArray(),
            ct);

        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpGet($"{ApiRoutes.Rooms}/{{id:guid}}")]
    public async Task<IActionResult> GetAsync(Guid id, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var room = await rooms.GetRoomAsync(id, ct);
        if (room is null)
        {
            return ApiErrorResults.NotFound(
                "room_not_found",
                "Room was not found.");
        }

        if (!room.IsPublic)
        {
            var decision = roomAccessPolicy.CanRead(userId, room.Members.Select(m => m.Id));
            if (!decision.IsAllowed)
            {
                return ApiErrorResults.Forbidden(
                    "forbidden",
                    decision.DenialReason ?? "You are not a member of this room.");
            }
        }

        return Ok(MapRoom(room));
    }

    [HttpPost($"{ApiRoutes.Rooms}/{{id:guid}}/join")]
    public async Task<IActionResult> JoinAsync(Guid id, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var current = await users.FindAccountByIdAsync(userId, ct);
        if (current is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        var room = await rooms.GetRoomAsync(id, ct);
        if (room is null)
        {
            return ApiErrorResults.NotFound(
                "room_not_found",
                "Room was not found.");
        }

        if (!room.IsPublic)
        {
            return ApiErrorResults.Forbidden(
                "forbidden",
                "Cannot join a private room without an invitation.");
        }

        if (!room.Members.Any(m => m.Id == userId))
        {
            await rooms.JoinRoomAsync(id, userId, ct);
        }

        var updated = await rooms.GetRoomAsync(id, ct) ?? room;
        var dto = MapRoom(updated);

        await notifier.AddUserToRoomGroupAsync(current.Username, id, ct);
        await notifier.NotifyRoomCreatedOrUpdatedAsync(
            new RoomCreatedOrUpdatedEvent(dto),
            updated.Members.Select(m => m.Username).ToArray(),
            ct);

        return Ok(dto);
    }

    [HttpPost($"{ApiRoutes.Rooms}/{{id:guid}}/members")]
    public async Task<IActionResult> AddMemberAsync(
        Guid id,
        [FromBody] AddRoomMemberRequest request,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var identifier = request.Username?.Trim();
        if (string.IsNullOrWhiteSpace(identifier))
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Username is required.");
        }

        var room = await rooms.GetRoomAsync(id, ct);
        if (room is null)
        {
            return ApiErrorResults.NotFound(
                "room_not_found",
                "Room was not found.");
        }

        var memberIds = room.Members.Select(m => m.Id).ToArray();
        var membershipDecision = roomAccessPolicy.CanAccessRoom(userId, RoomAccessAction.Invite, memberIds);
        if (!membershipDecision.IsAllowed)
        {
            return ApiErrorResults.Forbidden(
                "forbidden",
                membershipDecision.DenialReason ?? "You are not allowed to invite members to this room.");
        }

        var target = identifier.Contains('@')
            ? await users.FindAccountByEmailAsync(identifier, ct)
            : await users.FindAccountByNameAsync(identifier, ct);

        if (target is null)
        {
            return ApiErrorResults.NotFound(
                "user_not_found",
                "User was not found.");
        }

        var userContacts = await contacts.GetContactsAsync(userId, ct);
        var inviteDecision = roomAccessPolicy.CanInviteMembers(
            userId,
            memberIds,
            userContacts.Select(c => c.Id),
            [target.Id]);

        if (!inviteDecision.IsAllowed)
        {
            return ApiErrorResults.Forbidden(
                "forbidden",
                inviteDecision.DenialReason ?? "You are not allowed to invite this user.");
        }

        var added = await rooms.AddRoomMemberAsync(id, target.Id, ct);
        if (!added)
        {
            return ApiErrorResults.Conflict(
                "already_member",
                "User is already a member of this room.");
        }

        var updated = await rooms.GetRoomAsync(id, ct) ?? room;
        var dto = MapRoom(updated);

        await notifier.AddUserToRoomGroupAsync(target.Username, id, ct);
        await notifier.NotifyRoomCreatedOrUpdatedAsync(
            new RoomCreatedOrUpdatedEvent(dto),
            updated.Members.Select(m => m.Username).ToArray(),
            ct);

        return Ok(dto);
    }

    [HttpDelete($"{ApiRoutes.Rooms}/{{id:guid}}/members/{{username}}")]
    public async Task<IActionResult> RemoveMemberAsync(
        Guid id,
        string username,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var room = await rooms.GetRoomAsync(id, ct);
        if (room is null)
        {
            return ApiErrorResults.NotFound(
                "room_not_found",
                "Room was not found.");
        }

        var readDecision = roomAccessPolicy.CanRead(userId, room.Members.Select(m => m.Id));
        if (!readDecision.IsAllowed)
        {
            return ApiErrorResults.Forbidden(
                "forbidden",
                readDecision.DenialReason ?? "You are not a member of this room.");
        }

        var target = await users.FindAccountByNameAsync(username.Trim(), ct);
        if (target is null)
        {
            return ApiErrorResults.NotFound(
                "user_not_found",
                "User was not found.");
        }

        if (target.Id != userId && room.OwnerId != userId)
        {
            return ApiErrorResults.Forbidden(
                "forbidden",
                "Only the room owner can remove other members.");
        }

        if (target.Id == room.OwnerId)
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Room owner cannot be removed.");
        }

        var removed = await rooms.RemoveRoomMemberAsync(id, target.Id, ct);
        if (!removed)
        {
            return ApiErrorResults.NotFound(
                "member_not_found",
                "Member was not found in this room.");
        }

        await notifier.RemoveUserFromRoomGroupAsync(target.Username, id, ct);

        var updated = await rooms.GetRoomAsync(id, ct);
        if (updated is not null)
        {
            var dto = MapRoom(updated);
            var recipients = updated.Members
                .Select(m => m.Username)
                .Append(target.Username)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            await notifier.NotifyRoomCreatedOrUpdatedAsync(
                new RoomCreatedOrUpdatedEvent(dto),
                recipients,
                ct);
        }

        return NoContent();
    }

    [HttpGet($"{ApiRoutes.Rooms}/{{id:guid}}/messages")]
    public async Task<IActionResult> GetMessagesAsync(Guid id, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var current = await users.FindAccountByIdAsync(userId, ct);
        if (current is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        var room = await rooms.GetRoomAsync(id, ct);
        if (room is null)
        {
            return ApiErrorResults.NotFound(
                "room_not_found",
                "Room was not found.");
        }

        var decision = roomAccessPolicy.CanRead(userId, room.Members.Select(m => m.Id));
        if (!decision.IsAllowed)
        {
            return ApiErrorResults.Forbidden(
                "forbidden",
                decision.DenialReason ?? "You are not a member of this room.");
        }

        var history = await messages.GetRoomMessagesAsync(id, userId, ct);
        var dtos = await MessageDtoMapper.MapManyAsync(history, users, current.Username, ct);

        return Ok(dtos);
    }

    [HttpGet($"{ApiRoutes.Rooms}/{{id:guid}}/messages/search")]
    public async Task<IActionResult> SearchMessagesAsync(
        Guid id,
        [FromQuery] string? query,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var trimmedQuery = query?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedQuery) || string.IsNullOrEmpty(likeEscaper.BuildContainsPattern(trimmedQuery)))
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Search query is required.");
        }

        var current = await users.FindAccountByIdAsync(userId, ct);
        if (current is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        var room = await rooms.GetRoomAsync(id, ct);
        if (room is null)
        {
            return ApiErrorResults.NotFound(
                "room_not_found",
                "Room was not found.");
        }

        var decision = roomAccessPolicy.CanSearch(userId, room.Members.Select(m => m.Id));
        if (!decision.IsAllowed)
        {
            return ApiErrorResults.Forbidden(
                "forbidden",
                decision.DenialReason ?? "You are not allowed to search this room.");
        }

        var found = await messages.SearchMessagesAsync(
            userId,
            trimmedQuery,
            roomId: id,
            cancellationToken: ct);
        var dtos = await MessageDtoMapper.MapManyAsync(found, users, current.Username, ct);

        return Ok(dtos);
    }
}
