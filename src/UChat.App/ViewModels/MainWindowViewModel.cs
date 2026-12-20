using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using UChat.Protocol.Client;
using UChat.Protocol.Contracts;
using UChat.Protocol.SignalR;

namespace UChat.App.ViewModels;

public sealed class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly ApiClient _api;
    private readonly SignalRClient _signalR;
    private readonly LocalAccountStore _accountStore = new();
    private readonly CancellationTokenSource _lifetimeCts = new();
    private CancellationTokenSource _sessionCts = new();

    private AuthResponse? _session;
    private IReadOnlyList<UserDto> _users = [];
    private IReadOnlyList<UserDto> _recentUsers = [];
    private IReadOnlyList<string> _pinnedUsers = [];
    private UserProfileDto? _myProfile;
    private string? _currentPeer;
    private IReadOnlyList<MessageDto> _messages = [];
    private string _status = "";
    private string _operationMessage = "";
    private bool _connected;
    private bool _isBusy;
    private int _busyCount;
    private int _reconnectStarted;

    public event Action<string, string>? ErrorOccurred;

    public MainWindowViewModel(ApiClient api, SignalRClient signalR)
    {
        _api = api;
        _signalR = signalR;

        _signalR.MessageReceived += OnMessageReceived;
        _signalR.MessageUpdated += OnMessageUpdated;
        _signalR.MessageDeleted += OnMessageDeleted;

        _signalR.Reconnecting += _ =>
            Dispatcher.UIThread.Post(() => SetStatus("Reconnecting…", connected: false));

        _signalR.Reconnected += _ =>
            Dispatcher.UIThread.Post(async () =>
            {
                SetStatus("online", connected: true);
                await RefreshUsersAsync();
            });

        _signalR.Closed += exception => Dispatcher.UIThread.Post(() =>
        {
            SetStatus("Connection lost. Retrying…", connected: false);
            if (_session is not null)
                _ = ReconnectUntilConnectedAsync(_sessionCts.Token);
        });
    }

    public string Username => _session?.Username ?? "";

    public IReadOnlyList<UserDto> Users
    {
        get => _users;
        private set
        {
            SetProperty(ref _users, value);
        }
    }

    public IReadOnlyList<UserDto> RecentUsers
    {
        get => _recentUsers;
        private set => SetProperty(ref _recentUsers, value);
    }

    public IReadOnlyList<string> PinnedUsers
    {
        get => _pinnedUsers;
        private set => SetProperty(ref _pinnedUsers, value);
    }

    public UserProfileDto? MyProfile
    {
        get => _myProfile;
        private set => SetProperty(ref _myProfile, value);
    }

    public string? CurrentPeer
    {
        get => _currentPeer;
        private set
        {
            SetProperty(ref _currentPeer, value);
        }
    }

    public IReadOnlyList<MessageDto> Messages
    {
        get => _messages;
        private set
        {
            SetProperty(ref _messages, value);
        }
    }

    public string Status
    {
        get => _status;
        private set
        {
            SetProperty(ref _status, value);
        }
    }

    public string OperationMessage
    {
        get => _operationMessage;
        private set => SetProperty(ref _operationMessage, value);
    }

    public bool Connected
    {
        get => _connected;
        private set
        {
            SetProperty(ref _connected, value);
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public event Action? Authenticated;
    public event Action? LoggedOut;

    public async Task<AuthResponse> AuthenticateAsync(string username, string password, bool register)
    {
        var session = register
            ? await _api.RegisterAsync(new RegisterRequest(username, password), _lifetimeCts.Token)
            : await _api.LoginAsync(new LoginRequest(username, password), _lifetimeCts.Token);

        return string.IsNullOrWhiteSpace(session.Username)
            ? session with { Username = username.Trim() }
            : session;
    }

    public async Task OpenMessengerAsync(AuthResponse session)
    {
        _session = session;
        _sessionCts.Cancel();
        _sessionCts.Dispose();
        _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);

        LoadLocalAccountData(session.Username);
        Authenticated?.Invoke();
        await LoadRemoteAccountDataAsync();
        await RefreshUsersAsync();

        try
        {
            await _signalR.StartAsync(_sessionCts.Token);
            SetStatus("online");
        }
        catch (OperationCanceledException) { }
        catch
        {
            ReportError("failed to connect", "check that the server is running and try again.");
            SetStatus("Failed to connect to live chat.", connected: false);
        }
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

        SetBusy(true);
        try
        {
            var users = await _api.GetUsersAsync(_sessionCts.Token);
            var otherUsers = users
                .Where(user => !string.Equals(user.Username, Username, StringComparison.OrdinalIgnoreCase))
                .DistinctBy(user => user.Username, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var selectedPeer = CurrentPeer;
            Users = otherUsers;

            var recentUsers = new List<UserDto>();
            foreach (var user in otherUsers)
            {
                try
                {
                    var history = await _api.GetMessagesAsync(user.Username, _sessionCts.Token);
                    if (history.Length > 0) recentUsers.Add(user);
                }
                catch (OperationCanceledException) { throw; }
                catch (ApiException exception) when (!IsConnectionFailure(exception)) { }
            }
            RecentUsers = recentUsers;

            if (selectedPeer is null && otherUsers.Length > 0)
            {
                CurrentPeer = otherUsers[0].Username;
                await LoadConversationAsync(otherUsers[0].Username);
            }
            else if (CurrentPeer is { } peer)
            {
                await LoadConversationAsync(peer);
            }

            if (Connected)
                SetStatus("online");
        }
        catch (OperationCanceledException) { }
        catch (ApiException exception)
        {
            ReportError("failed to load users", exception.Message);
            if (IsConnectionFailure(exception))
                SetStatus("offline", connected: false);
        }
        catch
        {
            ReportError("failed to load users", "check your connection and try again.");
            SetStatus("offline", connected: false);
        }
        finally
        {
            SetBusy(false);
        }
    }

    public UserDto? FindUser(string username) => Users.FirstOrDefault(user =>
        string.Equals(user.Username, username, StringComparison.OrdinalIgnoreCase));

    public async Task<UserDto[]?> SearchUsersAsync(string query, CancellationToken cancellationToken = default)
    {
        if (_session is null) return null;

        IReadOnlyList<UserDto> source = Users;
        try
        {
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_sessionCts.Token, cancellationToken);
            var remoteUsers = await _api.GetUsersAsync(linkedCts.Token);
            var otherUsers = remoteUsers
                .Where(user => !string.Equals(user.Username, Username, StringComparison.OrdinalIgnoreCase))
                .DistinctBy(user => user.Username, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (!UsersEqual(Users, otherUsers))
                Users = otherUsers;

            source = otherUsers;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Fall back to the cached user list if the server cannot be reached.
        }

        if (string.IsNullOrWhiteSpace(query)) return source.ToArray();

        return source.Where(user =>
                !string.Equals(user.Username, Username, StringComparison.OrdinalIgnoreCase) &&
                (user.Username.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                 (user.DisplayName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                 (user.Email?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)))
            .ToArray();
    }

    private static bool UsersEqual(IReadOnlyList<UserDto> current, IReadOnlyList<UserDto> updated)
    {
        if (current.Count != updated.Count) return false;
        for (var i = 0; i < current.Count; i++)
        {
            if (current[i] != updated[i]) return false;
        }
        return true;
    }

    private async Task SyncUsersQuietlyAsync()
    {
        if (_session is null) return;

        try
        {
            var remoteUsers = await _api.GetUsersAsync(_sessionCts.Token);
            var otherUsers = remoteUsers
                .Where(user => !string.Equals(user.Username, Username, StringComparison.OrdinalIgnoreCase))
                .DistinctBy(user => user.Username, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (!UsersEqual(Users, otherUsers))
                Users = otherUsers;
        }
        catch
        {
            // Ignore transient refresh errors during background sync.
        }
    }

    public async Task<UserProfileDto?> GetUserProfileAsync(string username)
    {
        if (string.Equals(username, Username, StringComparison.OrdinalIgnoreCase))
            return MyProfile ?? new UserProfileDto(username, DisplayName: username, AvatarColor: "#D98F93");

        try
        {
            return await _api.GetUserProfileAsync(username, _sessionCts.Token);
        }
        catch
        {
            var user = FindUser(username);
            return user is null
                ? null
                : new UserProfileDto(user.Username, user.DisplayName, user.Email);
        }
    }

    public async Task<UserProfileDto> UpdateMyProfileAsync(UpdateProfileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var localProfile = new UserProfileDto(
            request.Username ?? Username,
            request.DisplayName,
            request.Email,
            request.Bio,
            request.AvatarColor,
            request.AvatarData);

        MyProfile = localProfile;
        if (_session is not null)
            _session = _session with { Username = request.Username ?? Username };
        SaveLocalAccountData();

        try
        {
            var serverProfile = await _api.UpdateMyProfileAsync(request, _sessionCts.Token);
            MyProfile = serverProfile with
            {
                Username = request.Username ?? serverProfile.Username,
                DisplayName = request.DisplayName,
                Email = request.Email,
                Bio = request.Bio,
                AvatarColor = request.AvatarColor,
                AvatarData = request.AvatarData
            };
            if (_session is not null)
                _session = _session with { Username = MyProfile.Username };
            SaveLocalAccountData();
        }
        catch
        {
            // Keep the profile locally if the server does not have profile routes yet.
        }

        return MyProfile!;
    }

    public async Task SetPinnedUserAsync(string username, bool pinned)
    {
        var names = PinnedUsers.ToList();
        names.RemoveAll(name => string.Equals(name, username, StringComparison.OrdinalIgnoreCase));
        if (pinned) names.Add(username);
        PinnedUsers = names;
        SaveLocalAccountData();

        try
        {
            var result = await _api.UpdatePinnedUsersAsync(
                new UpdatePinnedUsersRequest(names.ToArray()), _sessionCts.Token);
            PinnedUsers = result.Usernames;
            SaveLocalAccountData();
        }
        catch
        {
            // Local account storage keeps pins available until the server route is implemented.
        }
    }

    private void LoadLocalAccountData(string username)
    {
        var saved = _accountStore.Load(username);
        PinnedUsers = saved?.PinnedUsers ?? [];
        MyProfile = saved is null
            ? new UserProfileDto(username, DisplayName: username, AvatarColor: "#D98F93")
            : new UserProfileDto(saved.Username, saved.DisplayName, saved.Email, saved.Bio, saved.AvatarColor, saved.AvatarData);
    }

    private async Task LoadRemoteAccountDataAsync()
    {
        if (_session is null) return;

        try
        {
            var localProfile = MyProfile;
            var remoteProfile = await _api.GetUserProfileAsync(Username, _sessionCts.Token);
            MyProfile = remoteProfile with
            {
                DisplayName = localProfile is null ? remoteProfile.DisplayName : localProfile.DisplayName,
                Email = localProfile is null ? remoteProfile.Email : localProfile.Email,
                Bio = localProfile is null ? remoteProfile.Bio : localProfile.Bio,
                AvatarColor = localProfile?.AvatarColor ?? remoteProfile.AvatarColor ?? "#D98F93",
                AvatarData = localProfile?.AvatarData ?? remoteProfile.AvatarData
            };
            SaveLocalAccountData();
        }
        catch
        {
            // Keep the local profile when the server does not expose profile routes yet.
        }

        try
        {
            var result = await _api.GetPinnedUsersAsync(_sessionCts.Token);
            PinnedUsers = result.Usernames;
            SaveLocalAccountData();
        }
        catch
        {
            // Keep local pins when the server does not expose the pinned-users route yet.
        }
    }

    private void SaveLocalAccountData()
    {
        if (_session is null) return;
        var profile = MyProfile;
        _accountStore.Save(new LocalAccountData(
            Username,
            profile?.DisplayName,
            profile?.Email,
            profile?.Bio,
            profile?.AvatarColor ?? "#D98F93",
            profile?.AvatarData,
            PinnedUsers.ToArray()));
    }

    public async Task LoadConversationAsync(string peer)
    {
        if (_session is null) return;

        SetBusy(true);
        try
        {
            var history = await _api.GetMessagesAsync(peer, _sessionCts.Token);
            Messages = history
                .Where(message => !message.IsDeleted)
                .DistinctBy(message => message.Id)
                .OrderBy(message => message.SentAt)
                .ToList();
            if (Messages.Count > 0 && FindUser(peer) is { } recentUser &&
                !RecentUsers.Any(user => string.Equals(user.Username, peer, StringComparison.OrdinalIgnoreCase)))
                RecentUsers = RecentUsers.Append(recentUser).ToArray();
        }
        catch (OperationCanceledException) { }
        catch (ApiException exception)
        {
            ReportError("failed to load conversation", exception.Message);
            if (IsConnectionFailure(exception)) SetStatus("offline", connected: false);
        }
        catch
        {
            ReportError("failed to load conversation", "check your connection and try again.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task<bool> SendMessageAsync(string text)
    {
        if (_session is null || CurrentPeer is not { } peer)
            return false;

        return await SendMessageAsync(new SendMessageRequest(peer, null, text));
    }

    public async Task<bool> SendMessageAsync(SendMessageRequest request)
    {
        if (_session is null || request is null)
            return false;

        SetBusy(true);
        try
        {
            var sent = await _api.SendMessageAsync(request, _sessionCts.Token);

            AddOrUpdateMessage(sent);
            if (CurrentPeer is { } peer && FindUser(peer) is { } recentUser &&
                !RecentUsers.Any(user => string.Equals(user.Username, peer, StringComparison.OrdinalIgnoreCase)))
                RecentUsers = RecentUsers.Append(recentUser).ToArray();
            OperationMessage = "";
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (ApiException exception)
        {
            ReportError("failed to send message", exception.Message);
            if (IsConnectionFailure(exception)) SetStatus("offline", connected: false);
            return false;
        }
        catch
        {
            ReportError("failed to send message", "check your connection and try again.");
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    public Task<byte[]> DownloadAttachmentAsync(Guid id) => _api.DownloadAttachmentAsync(id, _sessionCts.Token);

    public async Task<AttachmentDto> UploadAttachmentAsync(string fileName, string contentType, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            using var content = new System.IO.MemoryStream(data, writable: false);
            return await _api.UploadAttachmentAsync(fileName, contentType, content, _sessionCts.Token);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception)
        {
            ReportError("failed to attach file", exception.Message);
            throw;
        }
    }

    public async Task<bool> EditMessageAsync(Guid messageId, string newText)
    {
        if (_session is null) return false;

        SetBusy(true);
        try
        {
            var updated = await _api.EditMessageAsync(
                messageId,
                new EditMessageRequest(newText),
                _sessionCts.Token);

            AddOrUpdateMessage(updated);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (ApiException exception)
        {
            ReportError("failed to edit message", exception.Message);
            if (IsConnectionFailure(exception)) SetStatus("offline", connected: false);
            return false;
        }
        catch
        {
            ReportError("failed to edit message", "check your connection and try again.");
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task<bool> DeleteMessageAsync(Guid messageId)
    {
        if (_session is null) return false;

        SetBusy(true);
        try
        {
            await _api.DeleteMessageAsync(messageId, _sessionCts.Token);
            RemoveMessage(messageId);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (ApiException exception)
        {
            ReportError("failed to delete message", exception.Message);
            if (IsConnectionFailure(exception)) SetStatus("offline", connected: false);
            return false;
        }
        catch
        {
            ReportError("failed to delete message", "check your connection and try again.");
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ReconnectUntilConnectedAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _reconnectStarted, 1) == 1) return;

        try
        {
            while (!cancellationToken.IsCancellationRequested && _session is not null)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
                    await _signalR.StartAsync(cancellationToken);

                    SetStatus("online");
                    await RefreshUsersAsync();

                    return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch
                {
                    SetStatus("offline", connected: false);
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _reconnectStarted, 0);
        }
    }

    private void OnMessageReceived(MessageDto message) =>
        Dispatcher.UIThread.Post(() =>
        {
            EnsurePeerKnown(message);
            if (IsMessageForCurrentChat(message))
                AddOrUpdateMessage(message);
        });

    private void EnsurePeerKnown(MessageDto message)
    {
        if (_session is null || message.RoomId is not null)
            return;

        var peer = string.Equals(message.From, Username, StringComparison.OrdinalIgnoreCase)
            ? message.To
            : message.From;

        if (string.IsNullOrWhiteSpace(peer) ||
            string.Equals(peer, Username, StringComparison.OrdinalIgnoreCase))
            return;

        var peerUser = FindUser(peer);
        if (peerUser is null)
        {
            peerUser = new UserDto(peer);
            Users = Users.Append(peerUser).ToArray();
            _ = SyncUsersQuietlyAsync();
        }

        if (!RecentUsers.Any(user => string.Equals(user.Username, peer, StringComparison.OrdinalIgnoreCase)))
            RecentUsers = RecentUsers.Append(peerUser).ToArray();
    }

    private void OnMessageUpdated(MessageDto message) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (IsMessageForCurrentChat(message))
                AddOrUpdateMessage(message);
        });

    private void OnMessageDeleted(MessageDeletedEvent message) =>
        Dispatcher.UIThread.Post(() => RemoveMessage(message.Id));

    private bool IsMessageForCurrentChat(MessageDto message) =>
        CurrentPeer is { } peer &&
        ((string.Equals(message.From, Username, StringComparison.OrdinalIgnoreCase) &&
          string.Equals(message.To, peer, StringComparison.OrdinalIgnoreCase)) ||
         (string.Equals(message.From, peer, StringComparison.OrdinalIgnoreCase) &&
          string.Equals(message.To, Username, StringComparison.OrdinalIgnoreCase)));

    private void AddOrUpdateMessage(MessageDto message)
    {
        var messages = Messages.ToList();
        var index = messages.FindIndex(item => item.Id == message.Id);

        if (index >= 0)
            messages[index] = message;
        else
            messages.Add(message);

        Messages = messages.OrderBy(item => item.SentAt).ToList();
    }

    private void RemoveMessage(Guid id)
    {
        Messages = Messages.Where(message => message.Id != id).ToList();
    }

    public async Task SignOutAsync()
    {
        _sessionCts.Cancel();
        try
        {
            await _signalR.StopAsync();
        }
        catch { }

        if (_session is not null)
        {
            try
            {
                await _api.LogoutAsync();
            }
            catch (Exception exception)
            {
                if (exception is not OperationCanceledException)
                    ReportError("failed to log out", exception.Message);
            }
        }

        _session = null;
        CurrentPeer = null;
        Users = [];
        RecentUsers = [];
        Messages = [];
        LoggedOut?.Invoke();
    }

    private void SetStatus(string message, bool connected = true)
    {
        Status = message;
        Connected = connected;
        if (connected) OperationMessage = "";
    }

    private void ReportError(string title, string message)
    {
        OperationMessage = message;
        ErrorOccurred?.Invoke(title, message);
    }

    private static bool IsConnectionFailure(ApiException exception) =>
        exception.Code is "server_unavailable" or "timeout";

    private void SetBusy(bool busy)
    {
        var count = busy
            ? Interlocked.Increment(ref _busyCount)
            : Interlocked.Decrement(ref _busyCount);

        if (count < 0)
        {
            Interlocked.Exchange(ref _busyCount, 0);
            count = 0;
        }

        IsBusy = count > 0;
    }

    public void Dispose()
    {
        _lifetimeCts.Cancel();
        _sessionCts.Cancel();
        _sessionCts.Dispose();
        _lifetimeCts.Dispose();
    }
}
