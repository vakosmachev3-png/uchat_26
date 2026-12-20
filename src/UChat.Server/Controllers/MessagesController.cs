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
public sealed class MessagesController(
    IUserRepository users,
    IMessageRepository messages,
    IContactRepository contacts,
    IRoomRepository rooms,
    IRoomAccessPolicy roomAccessPolicy,
    ISqlLikeEscaper likeEscaper,
    ICurrentUser currentUser,
    IMessageNotifier notifier) : ControllerBase
{
    private const int MaxMessageLength = 690;
    private const int MaxEmojiLength = 32;

    [HttpGet(ApiRoutes.Messages)]
    public async Task<IActionResult> GetConversationAsync(
        [FromQuery] string? withUsername,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } senderId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var targetName = withUsername?.Trim();
        if (string.IsNullOrWhiteSpace(targetName))
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "The withUsername query parameter is required.");
        }

        var current = await users.FindAccountByIdAsync(senderId, ct);
        if (current is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        var other = await users.FindAccountByNameAsync(targetName, ct);
        if (other is null)
        {
            return ApiErrorResults.NotFound(
                "user_not_found",
                "User was not found.");
        }

        var history = await messages.GetConversationAsync(senderId, other.Id, ct);

        var dtos = history
            .Select(m => m.From == senderId
                ? MessageDtoMapper.Map(m, current.Username, other.Username, current.Username)
                : MessageDtoMapper.Map(m, other.Username, current.Username, current.Username))
            .ToArray();

        return Ok(dtos);
    }

    [HttpGet(ApiRoutes.MessageSearch)]
    public async Task<IActionResult> SearchDirectMessagesAsync(
        [FromQuery] string? query,
        [FromQuery] string? withUsername,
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

        Guid? withUserId = null;
        if (!string.IsNullOrWhiteSpace(withUsername))
        {
            var other = await users.FindAccountByNameAsync(withUsername.Trim(), ct);
            if (other is null)
            {
                return ApiErrorResults.NotFound(
                    "user_not_found",
                    "User was not found.");
            }

            withUserId = other.Id;
        }

        var found = await messages.SearchMessagesAsync(
            userId,
            trimmedQuery,
            roomId: null,
            withUserId: withUserId,
            cancellationToken: ct);

        var directMessages = found.Where(m => m.RoomId is null).ToArray();
        var dtos = await MessageDtoMapper.MapManyAsync(directMessages, users, current.Username, ct);

        return Ok(dtos);
    }

    [HttpPost(ApiRoutes.MessageSearch)]
    public async Task<IActionResult> SearchMessagesAsync(
        [FromBody] MessageSearchRequest request,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var trimmedQuery = request.Query?.Trim();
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

        if (request.RoomId is { } roomId)
        {
            var room = await rooms.GetRoomAsync(roomId, ct);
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
        }

        Guid? withUserId = null;
        if (!string.IsNullOrWhiteSpace(request.WithUsername))
        {
            var other = await users.FindAccountByNameAsync(request.WithUsername.Trim(), ct);
            if (other is null)
            {
                return ApiErrorResults.NotFound(
                    "user_not_found",
                    "User was not found.");
            }

            withUserId = other.Id;
        }

        var found = await messages.SearchMessagesAsync(
            userId,
            trimmedQuery,
            roomId: request.RoomId,
            withUserId: withUserId,
            cancellationToken: ct);

        var dtos = await MessageDtoMapper.MapManyAsync(found, users, current.Username, ct);
        var results = dtos.Select(d => new MessageSearchResultDto(d)).ToArray();

        return Ok(results);
    }

    [HttpPost($"{ApiRoutes.Messages}/{{id:guid}}/reactions")]
    public async Task<IActionResult> ToggleReactionAsync(
        Guid id,
        [FromBody] ToggleMessageReactionRequest request,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var emoji = request.Emoji?.Trim();
        if (string.IsNullOrWhiteSpace(emoji) || emoji.Length > MaxEmojiLength)
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "A valid reaction emoji is required.");
        }

        var current = await users.FindAccountByIdAsync(userId, ct);
        if (current is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        var existing = await messages.GetMessageAsync(id, ct);
        if (existing is null)
        {
            return ApiErrorResults.NotFound(
                "message_not_found",
                "Message was not found.");
        }

        if (existing.RoomId is { } roomId)
        {
            var room = await rooms.GetRoomAsync(roomId, ct);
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
                    decision.DenialReason ?? "You are not allowed to react to messages in this room.");
            }
        }
        else if (existing.From != userId && existing.To != userId)
        {
            return ApiErrorResults.Forbidden(
                "forbidden",
                "You cannot react to messages in conversations you are not part of.");
        }

        var updatedReactions = await messages.ToggleReactionAsync(id, userId, emoji, ct);
        if (updatedReactions is null)
        {
            return ApiErrorResults.NotFound(
                "message_not_found",
                "Message was not found.");
        }

        var matching = updatedReactions.FirstOrDefault(r => string.Equals(r.Emoji, emoji, StringComparison.Ordinal));
        var added = matching is not null && matching.Usernames.Contains(current.Username, StringComparer.OrdinalIgnoreCase);
        var count = matching?.Count ?? 0;

        var reactionEvent = new MessageReactionUpdatedEvent(id, emoji, current.Username, added, count);

        string? fromUsername = null;
        string? toUsername = null;
        if (existing.RoomId is null)
        {
            var sender = existing.From == userId ? current : await users.FindAccountByIdAsync(existing.From, ct);
            var recipient = existing.To == existing.From
                ? sender
                : existing.To == userId
                    ? current
                    : await users.FindAccountByIdAsync(existing.To, ct);
            fromUsername = sender?.Username;
            toUsername = recipient?.Username;
        }

        await notifier.NotifyMessageReactionUpdatedAsync(
            reactionEvent,
            existing.RoomId,
            fromUsername,
            toUsername,
            ct);

        return Ok(reactionEvent);
    }

    [HttpPatch($"{ApiRoutes.Messages}/{{id:guid}}")]
    public async Task<IActionResult> EditAsync(
        Guid id,
        [FromBody] EditMessageRequest request,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } senderId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        if (ValidateRequiredMessageText(request.Text) is { } validationError)
            return validationError;

        var existing = await messages.GetMessageAsync(id, ct);
        if (existing is null)
        {
            return ApiErrorResults.NotFound(
                "message_not_found",
                "Message was not found.");
        }

        if (existing.From != senderId)
        {
            return ApiErrorResults.Forbidden(
                "forbidden",
                "You can only edit your own messages.");
        }

        var updated = await messages.EditMessageAsync(id, request.Text, senderId, ct);
        if (updated is null)
        {
            return ApiErrorResults.NotFound(
                "message_not_found",
                "Message was not found.");
        }

        var sender = await users.FindAccountByIdAsync(updated.From, ct);
        if (sender is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        MessageDto dto;
        if (updated.RoomId is not null)
        {
            dto = MessageDtoMapper.Map(updated, sender.Username, null, sender.Username);
        }
        else
        {
            var recipient = updated.To == updated.From
                ? sender
                : await users.FindAccountByIdAsync(updated.To, ct);
            if (recipient is null)
            {
                return ApiErrorResults.NotFound(
                    "recipient_not_found",
                    "Recipient user was not found.");
            }

            dto = MessageDtoMapper.Map(updated, sender.Username, recipient.Username, sender.Username);
        }

        await notifier.NotifyMessageUpdatedAsync(dto, ct);

        return Ok(dto);
    }

    [HttpDelete($"{ApiRoutes.Messages}/{{id:guid}}")]
    public async Task<IActionResult> DeleteAsync(
        Guid id,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } senderId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var existing = await messages.GetMessageAsync(id, ct);
        if (existing is null)
        {
            return ApiErrorResults.NotFound(
                "message_not_found",
                "Message was not found.");
        }

        if (existing.From != senderId)
        {
            return ApiErrorResults.Forbidden(
                "forbidden",
                "You can only delete your own messages.");
        }

        var sender = await users.FindAccountByIdAsync(existing.From, ct);
        StoredAccount? recipient = existing.RoomId is null
            ? existing.To == existing.From
                ? sender
                : await users.FindAccountByIdAsync(existing.To, ct)
            : null;

        var deleted = await messages.DeleteMessageAsync(id, senderId, ct);
        if (!deleted)
        {
            return ApiErrorResults.NotFound(
                "message_not_found",
                "Message was not found.");
        }

        if (existing.RoomId is { } roomId)
        {
            await notifier.NotifyRoomMessageDeletedAsync(
                roomId,
                new MessageDeletedEvent(id),
                ct);
        }
        else if (sender is not null && recipient is not null)
        {
            await notifier.NotifyMessageDeletedAsync(
                sender.Username,
                recipient.Username,
                new MessageDeletedEvent(id),
                ct);
        }

        return NoContent();
    }

    [HttpPost(ApiRoutes.Messages)]
    public async Task<IActionResult> SendAsync(
        [FromBody] SendMessageRequest request,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } senderId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var recipientName = request.RecipientUsername?.Trim();
        var hasRecipient = !string.IsNullOrWhiteSpace(recipientName);
        var hasRoom = request.RoomId.HasValue && request.RoomId.Value != Guid.Empty;

        if (!hasRecipient && !hasRoom)
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Recipient username or room ID is required.");
        }

        if (hasRecipient && hasRoom)
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Specify either a recipient username or a room ID, not both.");
        }

        var attachmentIds = request.AttachmentIds is { Length: > 0 }
            ? request.AttachmentIds.Distinct().ToArray()
            : null;

        var text = request.Content;
        if (ValidateSendPayload(text, attachmentIds) is { } validationError)
            return validationError;

        var sender = await users.FindAccountByIdAsync(senderId, ct);
        if (sender is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        if (hasRoom)
        {
            var roomId = request.RoomId!.Value;
            var room = await rooms.GetRoomAsync(roomId, ct);
            if (room is null)
            {
                return ApiErrorResults.NotFound(
                    "room_not_found",
                    "Room was not found.");
            }

            var sendDecision = roomAccessPolicy.CanSend(senderId, room.Members.Select(m => m.Id));
            if (!sendDecision.IsAllowed)
            {
                return ApiErrorResults.Forbidden(
                    "forbidden",
                    sendDecision.DenialReason ?? "You are not a member of this room.");
            }

            ChatMessage? savedRoomMessage;
            try
            {
                savedRoomMessage = await messages.AddRoomMessageAsync(senderId, roomId, text, attachmentIds, ct);
            }
            catch (InvalidOperationException ex)
            {
                return ApiErrorResults.BadRequest("invalid_attachment", ex.Message);
            }

            if (savedRoomMessage is null)
            {
                return ApiErrorResults.Forbidden(
                    "forbidden",
                    "You are not a member of this room.");
            }

            var roomDto = MessageDtoMapper.Map(savedRoomMessage, sender.Username, null, sender.Username);
            await notifier.NotifyMessageCreatedAsync(roomDto, ct);

            return StatusCode(StatusCodes.Status201Created, roomDto);
        }

        var recipient = await users.FindAccountByNameAsync(recipientName!, ct);
        if (recipient is null)
        {
            return ApiErrorResults.NotFound(
                "recipient_not_found",
                "Recipient user was not found.");
        }

        ChatMessage? saved;
        try
        {
            saved = await messages.AddMessageAsync(senderId, recipient.Id, text, attachmentIds, ct);
        }
        catch (InvalidOperationException ex)
        {
            return ApiErrorResults.BadRequest("invalid_attachment", ex.Message);
        }

        if (saved is null)
        {
            return ApiErrorResults.NotFound(
                "recipient_not_found",
                "Recipient user was not found.");
        }

        if (recipient.Id != senderId)
        {
            await contacts.AddContactAsync(recipient.Id, senderId, ct);
        }

        var dto = MessageDtoMapper.Map(saved, sender.Username, recipient.Username, sender.Username);
        await notifier.NotifyMessageCreatedAsync(dto, ct);

        return StatusCode(StatusCodes.Status201Created, dto);
    }

    private static IActionResult? ValidateRequiredMessageText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Message text cannot be empty.");
        }

        if (text.Length > MaxMessageLength)
        {
            return ApiErrorResults.BadRequest(
                "message_too_long",
                $"Message text cannot exceed {MaxMessageLength} characters.");
        }

        return null;
    }

    private static IActionResult? ValidateSendPayload(string? text, Guid[]? attachmentIds)
    {
        var hasAttachments = attachmentIds is { Length: > 0 };
        if (string.IsNullOrWhiteSpace(text) && !hasAttachments)
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Message text cannot be empty.");
        }

        if (text is not null && text.Length > MaxMessageLength)
        {
            return ApiErrorResults.BadRequest(
                "message_too_long",
                $"Message text cannot exceed {MaxMessageLength} characters.");
        }

        return null;
    }
}
