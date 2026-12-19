using Microsoft.AspNetCore.Mvc;
using UChat.Data;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using UChat.Server.Auth;
using UChat.Server.Contracts;

namespace UChat.Server.Controllers;

[ApiController]
public sealed class UsersController(
    IUserRepository users,
    ICurrentUser currentUser) : ControllerBase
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

        var usernames = await users.ListUsernamesAsync(userId, ct);
        var result = usernames.Select(name => new UserDto(name)).ToArray();

        return Ok(result);
    }
}