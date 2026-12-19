using Microsoft.AspNetCore.SignalR.Client;
using UChat.Protocol.Client;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;

namespace UChat.Protocol.SignalR;

public sealed class SignalRClient : IAsyncDisposable
{
    private readonly HubConnection _connection;
    public HubConnectionState State => _connection.State;

    public event Action<Exception?>? Reconnecting;
    public event Action<string?>? Reconnected;
    public event Action<Exception?>? Closed;
    public event Action<MessageDto>? MessageReceived;
    public event Action<MessageDto>? MessageUpdated;
    public event Action<MessageDeletedEvent>? MessageDeleted;

    public SignalRClient(Uri serverAddress, ApiClient apiClient)
    {
        ArgumentNullException.ThrowIfNull(serverAddress);
        ArgumentNullException.ThrowIfNull(apiClient);

        var hubAddress = new Uri(serverAddress, ApiRoutes.ChatHub);

        _connection = new HubConnectionBuilder()
            .WithUrl(hubAddress, options =>
            {
                options.AccessTokenProvider =
                    () => Task.FromResult(apiClient.GetAccessToken());
            })
            .WithAutomaticReconnect()
            .Build();

        _connection.Reconnecting += exception =>
        {
            Reconnecting?.Invoke(exception);
            return Task.CompletedTask;
        };

        _connection.Reconnected += connectionId =>
        {
            Reconnected?.Invoke(connectionId);
            return Task.CompletedTask;
        };

        _connection.Closed += exception =>
        {
            Closed?.Invoke(exception);
            return Task.CompletedTask;
        };

        _connection.On<MessageDto>(
            "ReceiveMessage",
            message => MessageReceived?.Invoke(message));

        _connection.On<MessageDto>(
            "MessageUpdated",
            message => MessageUpdated?.Invoke(message));

        _connection.On<MessageDeletedEvent>(
            "MessageDeleted",
            message => MessageDeleted?.Invoke(message));
    }

    public Task StartAsync(CancellationToken cancellationToken = default) =>
        _connection.StartAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken = default) =>
        _connection.StopAsync(cancellationToken);

    public ValueTask DisposeAsync() =>
        _connection.DisposeAsync();
}