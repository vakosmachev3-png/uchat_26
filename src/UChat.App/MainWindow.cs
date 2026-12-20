using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using UChat.App.ViewModels;
using UChat.App.Views;
using UChat.Protocol.Contracts;

namespace UChat.App;

/// <summary>Application coordinator: switches views and connects presentation events to the view model.</summary>
public sealed class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly string _serverAddress;
    private readonly Func<Task>? _disposeAsync;

    private MessengerView? _messengerView;
    private PropertyChangedEventHandler? _messengerBindingHandler;
    private string? _profileDisplayName;
    private string? _profileUsername;
    private string? _profileBio;
    private string? _profileEmail;
    private string _avatarColor = "#D98F93";
    private Bitmap? _profilePhoto;
    private bool _profileOpenedFromSettings;
    private readonly Grid _windowRoot = new();
    private Control? _activeView;
    private ToastView? _activeToast;
    private LogoutConfirmationView? _logoutConfirmation;
    private CancellationTokenSource? _searchCts;

    public MainWindow(MainWindowViewModel viewModel, string serverAddress, Func<Task>? disposeAsync = null)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _serverAddress = serverAddress;
        _disposeAsync = disposeAsync;

        Title = "uchat";
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://UChat.App/Assets/uchat.ico")));
        Width = 940;
        Height = 690;
        MinWidth = 900;
        MinHeight = 600;
        Classes.Add("chat-window");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = _windowRoot;

        _viewModel.Authenticated += ShowMessengerView;
        _viewModel.LoggedOut += ShowAuthView;
        _viewModel.PeerProfileUpdated += profile =>
        {
            _messengerView?.UpsertPeerProfile(profile);
        };
        _viewModel.ErrorOccurred += (title, message) =>
        {
            Func<Task>? retry = title == "failed to send message" && _messengerView is { } messenger
                ? messenger.RetryCurrentMessageAsync
                : null;
            ShowErrorToast(title, message, retry);
        };

        ShowAuthView();

        Closed += async (_, _) =>
        {
            DetachMessengerEvents();
            _viewModel.Dispose();
            if (_disposeAsync is not null)
            {
                try { await _disposeAsync(); } catch { }
            }
        };
    }

    // Keep the previous constructor signature for existing tests and callers.
    public MainWindow(MainWindowViewModel viewModel, string serverAddress, Action toggleTheme, Func<Task>? disposeAsync = null)
        : this(viewModel, serverAddress, disposeAsync)
    {
        ArgumentNullException.ThrowIfNull(toggleTheme);
    }

    private AuthView CreateAuthView()
    {
        var view = new AuthView(_viewModel.AuthenticateAsync);
        view.Authenticated += session => _ = _viewModel.OpenMessengerAsync(session);
        view.ErrorOccurred += (title, message) => ShowErrorToast(title, message);
        return view;
    }

    private void ShowAuthView()
    {
        Width = 940;
        Height = 690;
        DetachMessengerEvents();
        _messengerView = null;
        _profileDisplayName = null;
        _profileUsername = null;
        _profileBio = null;
        _profileEmail = null;
        _avatarColor = "#D98F93";
        _profilePhoto = null;
        SetView(CreateAuthView());
    }

    private void ShowMessengerView()
    {
        Width = 1280;
        Height = 800;
        DetachMessengerEvents();
        var view = _messengerView;
        if (view is null)
        {
            view = new MessengerView(_viewModel.Username, _serverAddress);
            view.SetTheme(Application.Current?.RequestedThemeVariant == Avalonia.Styling.ThemeVariant.Dark);
            var profile = _viewModel.MyProfile;
            view.SetOwnProfile(
                _viewModel.Username,
                profile?.DisplayName,
                profile?.AvatarColor ?? _avatarColor,
                CreateBitmap(profile?.AvatarData));
            view.PeerSelected += peer =>
            {
                _ = _viewModel.SelectPeerAsync(peer);
                _ = LoadPeerProfileAsync(view, peer);
            };
            view.SearchRequested += query => _ = SearchUsersForViewAsync(view, query);
            view.PeerProfileRequested += username => _ = ShowProfileViewAsync(username);
            view.SendRequested += _viewModel.SendMessageAsync;
            view.ErrorOccurred += (title, message) => ShowErrorToast(title, message);
            view.AttachmentUploadRequested += _viewModel.UploadAttachmentAsync;
            view.AttachmentDownloadRequested = _viewModel.DownloadAttachmentAsync;
            view.EditRequested += _viewModel.EditMessageAsync;
            view.DeleteRequested += _viewModel.DeleteMessageAsync;
            view.PinChanged += (username, pinned) => _ = _viewModel.SetPinnedUserAsync(username, pinned);
            view.LogoutRequested += ShowLogoutConfirmation;
            view.ProfileRequested += ShowOwnProfileView;
            view.SettingsRequested += ShowSettingsView;
            _messengerView = view;
        }
        else
        {
            view.SetTheme(Application.Current?.RequestedThemeVariant == Avalonia.Styling.ThemeVariant.Dark);
        }

        _messengerBindingHandler = (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.Users)) view.SetUsers(_viewModel.Users);
            else if (e.PropertyName == nameof(MainWindowViewModel.RecentUsers)) view.SetRecentUsers(_viewModel.RecentUsers);
            else if (e.PropertyName == nameof(MainWindowViewModel.PinnedUsers)) view.SetPinnedUsers(_viewModel.PinnedUsers);
            else if (e.PropertyName == nameof(MainWindowViewModel.MyProfile))
            {
                var profile = _viewModel.MyProfile;
                view.SetOwnProfile(
                    _viewModel.Username,
                    profile?.DisplayName,
                    profile?.AvatarColor ?? _avatarColor,
                    CreateBitmap(profile?.AvatarData));
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.CurrentPeer))
            {
                view.SelectPeer(_viewModel.CurrentPeer, notify: false);
                if (_viewModel.CurrentPeer is { } selectedPeer)
                    _ = LoadPeerProfileAsync(view, selectedPeer);
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.Messages)) view.SetHistory(_viewModel.Messages, _viewModel.Username);
            else if (e.PropertyName is nameof(MainWindowViewModel.Status) or nameof(MainWindowViewModel.Connected))
                view.SetStatus(_viewModel.Status, _viewModel.Connected);
            else if (e.PropertyName == nameof(MainWindowViewModel.IsBusy))
                view.SetBusy(_viewModel.IsBusy);
        };

        _viewModel.PropertyChanged += _messengerBindingHandler;
        _messengerView = view;
        view.SetUsers(_viewModel.Users);
        view.SetRecentUsers(_viewModel.RecentUsers);
        view.SetPinnedUsers(_viewModel.PinnedUsers);
        foreach (var peerProfile in _viewModel.PeerProfiles)
            view.UpsertPeerProfile(peerProfile);
        view.SetHistory(_viewModel.Messages, _viewModel.Username);
        view.SetStatus(_viewModel.Status, _viewModel.Connected);
        view.SetBusy(_viewModel.IsBusy);
        SetView(view);
        if (_viewModel.CurrentPeer is { } currentPeer)
            _ = LoadPeerProfileAsync(view, currentPeer);
    }

    private void ShowOwnProfileView()
    {
        _profileOpenedFromSettings = false;
        _ = ShowProfileViewAsync(_viewModel.Username, ShowMessengerView);
    }

    private void ShowOwnProfileFromSettings()
    {
        _profileOpenedFromSettings = true;
        _ = ShowProfileViewAsync(_viewModel.Username, ShowSettingsView, "back to settings");
    }

    private async Task LoadPeerProfileAsync(MessengerView view, string username)
    {
        var profile = await _viewModel.GetUserProfileAsync(username);
        if (profile is not null && ReferenceEquals(_messengerView, view))
            view.UpsertPeerProfile(profile);
    }

    private async Task SearchUsersForViewAsync(MessengerView view, string query)
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        if (string.IsNullOrWhiteSpace(query))
        {
            view.SetUsers(_viewModel.Users);
            return;
        }

        try
        {
            var users = await _viewModel.SearchUsersAsync(query, ct);
            if (!ct.IsCancellationRequested && users is not null && ReferenceEquals(_messengerView, view))
                view.SetSearchResults(users);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (!ct.IsCancellationRequested)
                ShowErrorToast("failed to search users", exception.Message);
        }
    }

    private async Task ShowProfileViewAsync(string username, Action? backRequested = null, string backLabel = "back to chats")
    {
        DetachMessengerEvents();
        var profile = await _viewModel.GetUserProfileAsync(username);
        if (profile is null)
        {
            ShowMessengerView();
            return;
        }

        var isOwnProfile = string.Equals(username, _viewModel.Username, StringComparison.OrdinalIgnoreCase);
        var view = new UserProfileView();
        view.SetProfile(
            profile.Username,
            profile.DisplayName,
            profile.Bio,
            profile.Email,
            profile.AvatarColor ?? MessengerView.GetAvatarColor(profile.Username),
            CreateBitmap(profile.AvatarData),
            isOwnProfile);
        view.SetBackLabel(backLabel);
        view.BackRequested += backRequested ?? ShowMessengerView;
        if (isOwnProfile) view.EditRequested += ShowEditProfileView;
        SetView(view);
    }

    private void ShowEditProfileView()
    {
        var profile = _viewModel.MyProfile;
        var view = new EditProfileView(
            _viewModel.Username,
            profile?.DisplayName ?? _profileDisplayName,
            profile?.Bio ?? _profileBio,
            profile?.Email ?? _profileEmail,
            profile?.AvatarColor ?? _avatarColor,
            CreateBitmap(profile?.AvatarData) ?? _profilePhoto);
        view.ErrorOccurred += (title, message) => ShowErrorToast(title, message);
        view.CancelRequested += () =>
        {
            if (_profileOpenedFromSettings) ShowSettingsView();
            else ShowOwnProfileView();
        };
        view.SaveRequested += async data =>
        {
            if (string.IsNullOrWhiteSpace(data.Username)) return false;
            var updated = await _viewModel.UpdateMyProfileAsync(new UpdateProfileRequest(
                data.Username,
                data.DisplayName,
                string.IsNullOrWhiteSpace(data.Email) ? null : data.Email,
                data.Bio,
                data.AvatarColor,
                CreateImageData(data.AvatarPhoto)));

            _profileUsername = updated.Username;
            _profileDisplayName = updated.DisplayName;
            _profileEmail = updated.Email;
            _profileBio = updated.Bio;
            _avatarColor = updated.AvatarColor ?? data.AvatarColor;
            _profilePhoto = CreateBitmap(updated.AvatarData);
            _messengerView?.SetOwnProfile(updated.Username, updated.DisplayName, _avatarColor, _profilePhoto);
            ShowOwnProfileView();
            return true;
        };
        SetView(view);
    }

    private void ShowSettingsView()
    {
        DetachMessengerEvents();
        var username = string.IsNullOrWhiteSpace(_profileUsername) ? _viewModel.Username : _profileUsername;
        var profile = _viewModel.MyProfile;
        var view = new SettingsView(
            username,
            profile?.DisplayName ?? _profileDisplayName,
            profile?.AvatarColor ?? _avatarColor,
            CreateBitmap(profile?.AvatarData) ?? _profilePhoto);
        view.SetTheme(Application.Current?.RequestedThemeVariant == Avalonia.Styling.ThemeVariant.Dark);
        view.BackRequested += ShowMessengerView;
        view.ProfileRequested += ShowOwnProfileFromSettings;
        view.ThemeRequested += isDark =>
        {
            var requestedTheme = isDark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
            if (Application.Current is Application app)
                app.RequestedThemeVariant = requestedTheme;
            RequestedThemeVariant = requestedTheme;
            view.SetTheme(isDark);
            _messengerView?.SetTheme(isDark);
        };
        view.LogoutRequested += ShowLogoutConfirmation;
        SetView(view);
    }

    private void SetView(Control view)
    {
        if (_activeView is not null)
            _windowRoot.Children.Remove(_activeView);
        _activeView = view;
        _windowRoot.Children.Insert(0, view);
    }

    private void ShowErrorToast(string title, string message, Func<Task>? retry = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ShowErrorToast(title, message, retry));
            return;
        }

        _activeToast?.DismissToast();
        var toast = new ToastView(title, message, retry)
        {
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            Margin = new Thickness(0, 46, 12, 0)
        };
        toast.DismissRequested += () =>
        {
            _windowRoot.Children.Remove(toast);
            if (ReferenceEquals(_activeToast, toast)) _activeToast = null;
        };
        _activeToast = toast;
        _windowRoot.Children.Add(toast);
    }

    private void ShowLogoutConfirmation()
    {
        if (_logoutConfirmation is not null) return;
        var dialog = new LogoutConfirmationView();
        dialog.CancelRequested += CloseLogoutConfirmation;
        dialog.ConfirmRequested += () =>
        {
            CloseLogoutConfirmation();
            _ = _viewModel.SignOutAsync();
        };
        _logoutConfirmation = dialog;
        _windowRoot.Children.Add(dialog);
    }

    private void CloseLogoutConfirmation()
    {
        if (_logoutConfirmation is null) return;
        _windowRoot.Children.Remove(_logoutConfirmation);
        _logoutConfirmation = null;
    }

    private static Bitmap? CreateBitmap(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 }) return null;
        using var stream = new MemoryStream(bytes);
        return new Bitmap(stream);
    }

    private static byte[]? CreateImageData(Bitmap? bitmap)
    {
        if (bitmap is null) return null;
        using var stream = new MemoryStream();
        bitmap.Save(stream, new PngBitmapEncoderOptions()); ;
        return stream.ToArray();
    }

    private void DetachMessengerEvents()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;

        if (_messengerBindingHandler is not null)
        {
            _viewModel.PropertyChanged -= _messengerBindingHandler;
            _messengerBindingHandler = null;
        }
    }
}
