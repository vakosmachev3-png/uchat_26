using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using UChat.Desktop.Services;
using UChat.Protocol.Contracts;

namespace UChat.Desktop.ViewModels;

public sealed class MainWindowViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly IUChatApiClient _api;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private CancellationTokenSource _refreshLoopCts = new();
    private AuthResponse? _session;
    private IReadOnlyList<string> _users = [];
    private string? _currentPeer;
    private IReadOnlyList<ChatMessage> _messages = [];
    private string _status = "";
    private bool _connected = true;

    public MainWindowViewModel(IUChatApiClient api)
    {
        _api = api;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public string ServerAddress => _api.ServerAddress;
    public string Username => _session?.Username ?? "";

    public IReadOnlyList<string> Users
    {
        get => _users;
        private set
        {
            _users = value;
            OnPropertyChanged();
        }
    }

    public string? CurrentPeer
    {
        get => _currentPeer;
        private set
        {
            _currentPeer = value;
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<ChatMessage> Messages
    {
        get => _messages;
        private set
        {
            _messages = value;
            OnPropertyChanged();
        }
    }

    public string Status
    {
        get => _status;
        private set
        {
            _status = value;
            OnPropertyChanged();
        }
    }

    public bool Connected
    {
        get => _connected;
        private set
        {
            _connected = value;
            OnPropertyChanged();
        }
    }

    public event Action? Authenticated;
    public event Action? LoggedOut;

    public Task<AuthResponse> AuthenticateAsync(CredentialsRequest credentials, bool register) =>
        register ? _api.SignUpAsync(credentials, _lifetimeCts.Token) : _api.LoginAsync(credentials, _lifetimeCts.Token);

    public async Task OpenMessengerAsync(AuthResponse session)
    {
        _session = session;
        _refreshLoopCts.Cancel();
        _refreshLoopCts.Dispose();
        _refreshLoopCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
        Authenticated?.Invoke();
        await RefreshUsersAsync();
        _ = RunPeriodicRefreshAsync(_refreshLoopCts.Token);
    }

    public async Task SelectPeerAsync(string? peer)
    {
        CurrentPeer = peer;
        if (peer is null)
        {
            Messages = [];
            return;
        }
        await LoadConversationAsync(peer);
    }

    public async Task RefreshUsersAsync()
    {
        if (_session is null) return;
        try
        {
            var users = await _api.GetUsersAsync(_session.Token, _refreshLoopCts.Token);
            var selectedPeer = CurrentPeer;
            Users = users;
            if (selectedPeer is null && users.Count > 0)
            {
                CurrentPeer = users[0];
                await LoadConversationAsync(users[0]);
            }
            else if (CurrentPeer is { } peer)
            {
                await LoadConversationAsync(peer);
            }
            SetStatus(users.Count == 0 ? "Створи ще один акаунт в іншому вікні, щоб почати чат." : "● На зв’язку");
        }
        catch (OperationCanceledException) { }
        catch { SetStatus("Немає з’єднання із сервером. Повторна спроба…", connected: false); }
    }

    public async Task LoadConversationAsync(string peer)
    {
        if (_session is null) return;
        try
        {
            var history = await _api.GetConversationAsync(_session.Token, peer, _refreshLoopCts.Token);
            Messages = history;
        }
        catch (OperationCanceledException) { }
        catch { SetStatus("Не вдалося завантажити історію.", connected: false); }
    }

    public async Task<bool> SendMessageAsync(string text)
    {
        if (_session is null || CurrentPeer is not { } peer) return false;
        try
        {
            await _api.SendMessageAsync(_session.Token, peer, text, _refreshLoopCts.Token);
            await LoadConversationAsync(peer);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (ApiException exception) { SetStatus(exception.Message, connected: false); return false; }
        catch { SetStatus("Сервер недоступний. Повідомлення не надіслане.", connected: false); return false; }
    }

    private async Task RunPeriodicRefreshAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try { while (await timer.WaitForNextTickAsync(cancellationToken)) await RefreshUsersAsync(); }
        catch (OperationCanceledException) { }
    }

    public async Task SignOutAsync()
    {
        _refreshLoopCts.Cancel();
        if (_session is not null)
        {
            try { await _api.LogoutAsync(_session.Token); } catch { }
        }
        _session = null;
        CurrentPeer = null;
        Users = [];
        Messages = [];
        LoggedOut?.Invoke();
    }

    private void SetStatus(string message, bool connected = true)
    {
        Status = message;
        Connected = connected;
    }

    public void Dispose()
    {
        _lifetimeCts.Cancel();
        _refreshLoopCts.Cancel();
        _refreshLoopCts.Dispose();
        _lifetimeCts.Dispose();
    }
}