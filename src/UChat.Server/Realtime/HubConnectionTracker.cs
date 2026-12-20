using System.Collections.Concurrent;

namespace UChat.Server.Realtime;

public sealed class HubConnectionTracker
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _connectionsByUser =
        new(StringComparer.OrdinalIgnoreCase);

    public void Add(string username, string connectionId)
    {
        var connections = _connectionsByUser.GetOrAdd(
            username,
            _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal));
        connections[connectionId] = 0;
    }

    public void Remove(string username, string connectionId)
    {
        if (!_connectionsByUser.TryGetValue(username, out var connections))
        {
            return;
        }

        connections.TryRemove(connectionId, out _);
        if (connections.IsEmpty)
        {
            _connectionsByUser.TryRemove(username, out _);
        }
    }

    public IReadOnlyList<string> GetConnections(string username) =>
        _connectionsByUser.TryGetValue(username, out var connections)
            ? connections.Keys.ToArray()
            : [];
}
