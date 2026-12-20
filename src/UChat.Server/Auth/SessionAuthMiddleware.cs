using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using UChat.Data;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using UChat.Security;

namespace UChat.Server.Auth;

public sealed class SessionAuthMiddleware(RequestDelegate next)
{
    public const string SessionTokenItemKey = "UChat.SessionToken";

    private static readonly string RegisterPath = ApiRoutes.Register;
    private static readonly string LoginPath = ApiRoutes.Login;
    private static readonly string ChatHubPath = ApiRoutes.ChatHub;

    public async Task InvokeAsync(
        HttpContext context,
        ISessionService sessions,
        CurrentUserContext currentUser,
        IUserRepository users)
    {
        var path = context.Request.Path;

        if (path.Equals(RegisterPath, StringComparison.OrdinalIgnoreCase) ||
            path.Equals(LoginPath, StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        var isHub = path.StartsWithSegments(ChatHubPath, StringComparison.OrdinalIgnoreCase);
        var isProtectedApi = path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);

        if (!isHub && !isProtectedApi)
        {
            await next(context);
            return;
        }

        var token = BearerTokenHelper.Extract(context, allowQueryToken: isHub);
        if (string.IsNullOrWhiteSpace(token) || !sessions.TryValidateSession(token, out var userId))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(
                new ErrorResponse("unauthorized", "A valid Bearer token is required."),
                context.RequestAborted);
            return;
        }

        currentUser.UserId = userId;
        context.Items[SessionTokenItemKey] = token;

        if (isHub)
        {
            var account = await users.FindAccountByIdAsync(userId, context.RequestAborted);
            if (account is null)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(
                    new ErrorResponse("unauthorized", "A valid Bearer token is required."),
                    context.RequestAborted);
                return;
            }

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, account.Username)],
                authenticationType: "UChatSession");
            context.User = new ClaimsPrincipal(identity);
        }

        await next(context);
    }
}