using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UChat.Data;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using UChat.Server.Auth;
using UChat.Server.Contracts;
using UChat.Server.Realtime;

namespace UChat.Server.Controllers;

[ApiController]
public sealed class MessagesController(
    IUserRepository users,
    IMessageRepository messages,
    ICurrentUser currentUser,
    IMessageNotifier notifier) : ControllerBase
{
    private const int _maxMessageLength = 690;

    private static MessageDto MapToDto(ChatMessage message, string fromUsername, string toUsername) =>
    new(
        message.Id,
        fromUsername,
        toUsername,
        message.Text,
        message.SentAt,
        message.EditedAt,
        IsDeleted: false);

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
                ? MapToDto(m, current.Username, other.Username)
                : MapToDto(m, other.Username, current.Username))
            .ToArray();

        return Ok(dtos);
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

        if (ValidateMessageText(request.Text) is { } validationError)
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

        var recipient = updated.To == updated.From
            ? sender
            : await users.FindAccountByIdAsync(updated.To, ct);
        if (recipient is null)
        {
            return ApiErrorResults.NotFound(
                "recipient_not_found",
                "Recipient user was not found.");
        }

        var dto = MapToDto(updated, sender.Username, recipient.Username);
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
        var recipient = existing.To == existing.From
            ? sender
            : await users.FindAccountByIdAsync(existing.To, ct);

        var deleted = await messages.DeleteMessageAsync(id, senderId, ct);
        if (!deleted)
        {
            return ApiErrorResults.NotFound(
                "message_not_found",
                "Message was not found.");
        }

        if (sender is not null && recipient is not null)
        {
            await notifier.NotifyMessageDeletedAsync(
                sender.Username,
                recipient.Username,
                new MessageDeletedEvent(id),
                ct);
        }

        return NoContent();
    }

    private static IActionResult? ValidateMessageText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Message text cannot be empty.");
        }

        if (text.Length > _maxMessageLength)
        {
            return ApiErrorResults.BadRequest(
                "message_too_long",
                $"Message text cannot exceed {_maxMessageLength} characters.");
        }

        return null;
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

        var recipientName = request.To?.Trim();
        if (string.IsNullOrWhiteSpace(recipientName))
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Recipient username is required.");
        }

        if (ValidateMessageText(request.Text) is { } validationError)
            return validationError;

        var sender = await users.FindAccountByIdAsync(senderId, ct);
        if (sender is null)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "Authenticated account no longer exists.");
        }

        var recipient = await users.FindAccountByNameAsync(recipientName, ct);
        if (recipient is null)
        {
            return ApiErrorResults.NotFound(
                "recipient_not_found",
                "Recipient user was not found.");
        }

        var saved = await messages.AddMessageAsync(senderId, recipient.Id, request.Text, ct);
        if (saved is null)
        {
            return ApiErrorResults.NotFound(
                "recipient_not_found",
                "Recipient user was not found.");
        }

        var dto = MapToDto(saved, sender.Username, recipient.Username);

        await notifier.NotifyMessageCreatedAsync(dto, ct);

        return StatusCode(StatusCodes.Status201Created, dto);
    }
}