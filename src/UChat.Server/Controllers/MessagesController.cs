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
    private const int MaxMessageLength = 2000;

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

        if (string.IsNullOrWhiteSpace(request.Text))
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Message text cannot be empty.");
        }

        if (request.Text.Length > MaxMessageLength)
        {
            return ApiErrorResults.BadRequest(
                "message_too_long",
                $"Message text cannot exceed {MaxMessageLength} characters.");
        }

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

    private static MessageDto MapToDto(ChatMessage message, string fromUsername, string toUsername) =>
        new(
            message.Id,
            fromUsername,
            toUsername,
            message.Text,
            message.SentAt,
            message.EditedAt,
            IsDeleted: false);
}