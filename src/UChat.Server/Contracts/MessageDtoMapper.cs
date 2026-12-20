using UChat.Data;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;

namespace UChat.Server.Contracts;

public static class MessageDtoMapper
{
    public static MessageDto Map(
        ChatMessage message,
        string fromUsername,
        string? toUsername,
        string currentUsername) =>
        new(
            message.Id,
            fromUsername,
            message.RoomId is null ? toUsername : null,
            message.RoomId,
            string.IsNullOrEmpty(message.Text) ? null : message.Text,
            message.SentAt,
            message.EditedAt,
            IsDeleted: false,
            Attachments: MapAttachments(message.Attachments),
            Reactions: MapReactions(message.Reactions, currentUsername));

    public static async Task<MessageDto[]> MapManyAsync(
        IReadOnlyList<ChatMessage> messages,
        IUserRepository users,
        string currentUsername,
        CancellationToken ct)
    {
        if (messages.Count == 0)
        {
            return [];
        }

        var userIds = new HashSet<Guid>();
        foreach (var message in messages)
        {
            userIds.Add(message.From);
            if (message.RoomId is null && message.To != Guid.Empty)
            {
                userIds.Add(message.To);
            }
        }

        var usernamesById = new Dictionary<Guid, string>(userIds.Count);
        foreach (var id in userIds)
        {
            var account = await users.FindAccountByIdAsync(id, ct);
            if (account is not null)
            {
                usernamesById[id] = account.Username;
            }
        }

        var dtos = new MessageDto[messages.Count];
        for (var i = 0; i < messages.Count; i++)
        {
            var message = messages[i];
            var fromName = usernamesById.GetValueOrDefault(message.From, string.Empty);
            string? toName = message.RoomId is null
                ? usernamesById.GetValueOrDefault(message.To, string.Empty)
                : null;
            dtos[i] = Map(message, fromName, toName, currentUsername);
        }

        return dtos;
    }

    private static AttachmentDto[]? MapAttachments(IReadOnlyList<StoredAttachment>? attachments)
    {
        if (attachments is null || attachments.Count == 0)
        {
            return null;
        }

        return attachments
            .Select(a =>
            {
                var downloadUrl = ApiRoutes.Attachment(a.Id);
                var previewUrl = a.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                    ? downloadUrl
                    : null;
                return new AttachmentDto(a.Id, a.FileName, a.ContentType, a.SizeBytes, downloadUrl, previewUrl);
            })
            .ToArray();
    }

    private static MessageReactionDto[]? MapReactions(
        IReadOnlyList<StoredReaction>? reactions,
        string currentUsername)
    {
        if (reactions is null || reactions.Count == 0)
        {
            return null;
        }

        return reactions
            .Select(r => new MessageReactionDto(
                r.Emoji,
                r.Count,
                r.Usernames.Contains(currentUsername, StringComparer.OrdinalIgnoreCase)))
            .ToArray();
    }
}
