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
public sealed class AuthController(
    IUserRepository users,
    IPasswordHasher hasher,
    ISessionService sessions,
    IContactIdentifierValidator contactValidator) : ControllerBase
{
    [HttpPost(ApiRoutes.Register)]
    public async Task<IActionResult> RegisterAsync(
        [FromBody] RegisterRequest request,
        CancellationToken ct)
    {
        var username = request.Username?.Trim();
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(request.Password))
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Username and password are required.");
        }

        var email = request.Email?.Trim() ?? string.Empty;
        if (email.Length > 0)
        {
            var emailValidation = contactValidator.Validate(email);
            if (!emailValidation.IsValid || emailValidation.Kind != ContactIdentifierKind.Email)
            {
                return ApiErrorResults.BadRequest(
                    "validation_error",
                    emailValidation.ErrorMessage ?? "Email format is invalid.");
            }

            email = emailValidation.NormalizedIdentifier!;
        }

        var (salt, hash) = hasher.HashPassword(request.Password);

        var account = new StoredAccount(
            Id: Guid.NewGuid(),
            Username: username,
            Password: new PasswordDigest(salt, hash),
            Email: email,
            CreatedAt: DateTimeOffset.UtcNow);

        var created = await users.TryCreateAccountAsync(account, ct);
        if (!created)
        {
            return ApiErrorResults.Conflict(
                "username_taken",
                "Username is already taken.");
        }

        var token = sessions.CreateSession(account.Id);
        return StatusCode(
            StatusCodes.Status201Created,
            new AuthResponse(token, account.Username));
    }

    [HttpPost(ApiRoutes.Login)]
    public async Task<IActionResult> LoginAsync(
        [FromBody] LoginRequest request,
        CancellationToken ct)
    {
        var username = request.Username?.Trim();
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(request.Password))
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "Username and password are required.");
        }

        var account = await users.FindAccountByNameAsync(username, ct);

        if (account is null ||
            !hasher.VerifyPassword(
                request.Password,
                account.Password.Salt,
                account.Password.Hash))
        {
            return ApiErrorResults.Unauthorized(
                "invalid_credentials",
                "Invalid username or password.");
        }

        var token = sessions.CreateSession(account.Id);
        return Ok(new AuthResponse(token, account.Username));
    }

    [HttpPost(ApiRoutes.Logout)]
    public IActionResult Logout()
    {
        var token = HttpContext.Items[SessionAuthMiddleware.SessionTokenItemKey] as string
            ?? BearerTokenHelper.Extract(HttpContext);

        if (string.IsNullOrWhiteSpace(token) || !sessions.RevokeSession(token))
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        return NoContent();
    }
}
