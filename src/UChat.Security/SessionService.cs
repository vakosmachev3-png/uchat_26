using System.Security.Cryptography;
using System.Text;

namespace UChat.Security;

// Register once per server. Restarting the process ends all sessions.
public sealed class SessionService(TimeProvider? timeProvider = null) : ISessionService
{
    private const int TokenBytes = 32;
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly Dictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private DateTimeOffset _nextCleanup;

    private sealed record Session(Guid UserId, DateTimeOffset ExpiresAt);

    public string CreateSession(Guid userId)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("A user ID is required.", nameof(userId));
        }

        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            if (now >= _nextCleanup)
            {
                foreach (var (key, session) in _sessions)
                {
                    if (session.ExpiresAt <= now)
                    {
                        _sessions.Remove(key);
                    }
                }
                _nextCleanup = now.AddMinutes(5);
            }

            var entry = new Session(userId, now + Lifetime);
            string token;
            do
            {
                token = Convert.ToHexString(RandomNumberGenerator.GetBytes(TokenBytes));
            } while (!_sessions.TryAdd(GetKey(token), entry));

            return token;
        }
    }

    public bool TryValidateSession(string? token, out Guid userId)
    {
        userId = Guid.Empty;
        if (token?.Length != TokenBytes * 2)
        {
            return false;
        }

        string key = GetKey(token);
        lock (_gate)
        {
            if (!_sessions.TryGetValue(key, out var session))
            {
                return false;
            }

            if (session.ExpiresAt <= _clock.GetUtcNow())
            {
                _sessions.Remove(key);
                return false;
            }

            userId = session.UserId;
            return true;
        }
    }

    public bool RevokeSession(string? token)
    {
        if (token?.Length != TokenBytes * 2)
        {
            return false;
        }

        lock (_gate)
        {
            return _sessions.Remove(GetKey(token), out var session)
                && session.ExpiresAt > _clock.GetUtcNow();
        }
    }

    // Keep only a one-way digest of the random bearer token on the server.
    private static string GetKey(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
