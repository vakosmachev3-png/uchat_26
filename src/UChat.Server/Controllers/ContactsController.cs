using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UChat.Data;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using UChat.Security;
using UChat.Server.Auth;
using UChat.Server.Contracts;

namespace UChat.Server.Controllers;

[ApiController]
public sealed class ContactsController(
    IUserRepository users,
    IContactRepository contacts,
    IContactIdentifierValidator validator,
    ICurrentUser currentUser) : ControllerBase
{
    [HttpGet(ApiRoutes.Contacts)]
    public async Task<IActionResult> ListAsync(CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var list = await contacts.GetContactsAsync(userId, ct);
        var result = list
            .Select(u => new ContactDto(u.Username, u.DisplayName, u.AvatarUrl))
            .ToArray();

        return Ok(result);
    }

    [HttpPost(ApiRoutes.Contacts)]
    public async Task<IActionResult> AddAsync(
        [FromBody] AddContactRequest request,
        CancellationToken ct)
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

        var validation = validator.Validate(
            request.Username,
            current.Username,
            current.Email,
            current.Id);

        if (!validation.IsValid || validation.NormalizedIdentifier is null)
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                validation.ErrorMessage ?? "Contact identifier is invalid.");
        }

        var target = validation.Kind == ContactIdentifierKind.Email
            ? await users.FindAccountByEmailAsync(validation.NormalizedIdentifier, ct)
            : await users.FindAccountByNameAsync(validation.NormalizedIdentifier, ct);

        if (target is null)
        {
            return ApiErrorResults.NotFound(
                "user_not_found",
                "User was not found.");
        }

        var selfCheck = validator.Validate(
            request.Username,
            current.Username,
            current.Email,
            current.Id,
            target.Id);

        if (!selfCheck.IsValid)
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                selfCheck.ErrorMessage ?? "You cannot add yourself as a contact.");
        }

        var added = await contacts.AddContactAsync(userId, target.Id, ct);
        if (!added)
        {
            return ApiErrorResults.Conflict(
                "contact_exists",
                "User is already in your contacts.");
        }

        return StatusCode(
            StatusCodes.Status201Created,
            new ContactDto(target.Username, target.DisplayName, target.AvatarUrl));
    }

    [HttpDelete($"{ApiRoutes.Contacts}/{{username}}")]
    public Task<IActionResult> RemoveByRouteAsync(
        string username,
        CancellationToken ct) =>
        RemoveInternalAsync(username, ct);

    [HttpDelete(ApiRoutes.Contacts)]
    public Task<IActionResult> RemoveByQueryAsync(
        [FromQuery] string? username,
        CancellationToken ct) =>
        RemoveInternalAsync(username, ct);

    private async Task<IActionResult> RemoveInternalAsync(
        string? identifier,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var trimmed = identifier?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Contact identifier is required.");
        }

        var target = trimmed.Contains('@')
            ? await users.FindAccountByEmailAsync(trimmed, ct)
            : await users.FindAccountByNameAsync(trimmed, ct);

        if (target is null)
        {
            return ApiErrorResults.NotFound(
                "user_not_found",
                "User was not found.");
        }

        var removed = await contacts.RemoveContactAsync(userId, target.Id, ct);
        if (!removed)
        {
            return ApiErrorResults.NotFound(
                "contact_not_found",
                "Contact was not found.");
        }

        return NoContent();
    }
}
