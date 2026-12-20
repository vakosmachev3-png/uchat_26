using Microsoft.AspNetCore.Http;

namespace UChat.Server.Auth;

public static class BearerTokenHelper
{
    public static string? Extract(HttpContext context, bool allowQueryToken = false)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var token = header["Bearer ".Length..].Trim();
            if (!string.IsNullOrEmpty(token))
                return token;
        }

        if (allowQueryToken && context.Request.Query.TryGetValue("access_token", out var queryToken))
        {
            var value = queryToken.ToString().Trim();
            if (!string.IsNullOrEmpty(value))
                return value;
        }

        return null;
    }
}