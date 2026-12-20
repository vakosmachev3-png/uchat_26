using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using SvgControl = global::Avalonia.Svg.Skia.Svg;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Svg.Skia;
using Svg.Model;
using UChat.App;
using UChat.Protocol.Contracts;

namespace UChat.App.Views;

/// <summary>Messenger presentation: draws the roster and messages and raises user actions.</summary>
public sealed partial class MessengerView : UserControl
{
    private readonly Dictionary<string, Border> _peerRows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UserProfileDto> _peerProfiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Bitmap?> _peerAvatarBitmaps = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pinnedUsers = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IStorageFile> _selectedFiles = [];
    private IReadOnlyList<UserDto> _users = [];
    private IReadOnlyList<UserDto> _recentUsers = [];
    private IReadOnlyList<UserDto>? _searchResults;
    private IReadOnlyList<MessageDto> _lastHistory = [];
    private string _lastHistoryUsername = "";
    private Image? _profileMenuIcon;
    private SvgControl? _emojiIcon;
    private bool _connected;
    private bool _darkTheme;
    private string _username = "";

    public MessengerView() => InitializeComponent();

    public MessengerView(string username, string serverAddress)
    {
        InitializeComponent();

        _username = username;
        FooterText.Text = username;
        AccountAvatarText.Text = string.IsNullOrWhiteSpace(username)
            ? ""
            : GetInitials(username);

        SettingsButton.Click += (_, _) => SettingsRequested?.Invoke();
        TitleText.PointerPressed += (_, e) =>
        {
            if (CurrentPeer is not null)
            {
                e.Handled = true;
                PeerProfileRequested?.Invoke(CurrentPeer);
            }
        };
        PeerAvatar.PointerPressed += (_, e) =>
        {
            if (CurrentPeer is not null)
            {
                e.Handled = true;
                PeerProfileRequested?.Invoke(CurrentPeer);
            }
        };
        PeerPinButton.Click += (_, _) =>
        {
            if (CurrentPeer is not null) TogglePinned(CurrentPeer);
        };

        _profileMenuIcon = CreateProfileIcon(_darkTheme);
        var viewProfileItem = new MenuItem
        {
            Header = CreateMenuItemHeader(_profileMenuIcon!, "view profile"),
            Classes = { "account-menu-item" }
        };
        viewProfileItem.Click += (_, _) => ProfileRequested?.Invoke();
        var logoutItem = new MenuItem
        {
            Header = CreateMenuItemHeader(CreateLogoutIcon(), "log out"),
            Classes = { "account-menu-item", "logout-menu-item" }
        };
        logoutItem.Click += (_, _) => LogoutRequested?.Invoke();
        var accountMenu = new ContextMenu { Classes = { "account-menu" }, Items = { viewProfileItem, logoutItem } };
        AccountMenuButton.ContextMenu = accountMenu;
        AccountMenuButton.Click += (_, _) => accountMenu.Open(AccountMenuButton);
        accountMenu.Opened += (_, _) => SetAccountMenuExpanded(true);
        accountMenu.Closed += (_, _) => SetAccountMenuExpanded(false);

        SearchBox.TextChanged += (_, _) =>
        {
            _searchResults = null;
            RefreshUsers();
            SearchRequested?.Invoke(SearchBox.Text?.Trim() ?? "");
        };
        AttachmentButton.Click += async (_, _) => await ChooseAttachmentsAsync();
        _emojiIcon = new SvgControl(new Uri("avares://UChat.App/"))
        {
            Path = "/Assets/Icons/smile.svg",
            Width = 22,
            Height = 22,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        EmojiButton.Content = _emojiIcon;
        EmojiButton.Click += (_, _) => ShowEmojiMenu();
        SendButton.Click += async (_, _) => await SendCurrentMessageAsync();
        ComposerBox.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await SendCurrentMessageAsync();
            }
        };

        ApplySelectedPeerState(null);
    }

    public string? CurrentPeer { get; private set; }
    public event Action? ProfileRequested;
    public event Action<string>? PeerProfileRequested;
    public event Action? SettingsRequested;
    public event Action<string>? PeerSelected;
    public event Action<string>? SearchRequested;
    public event Func<SendMessageRequest, Task<bool>>? SendRequested;
    public event Action<string, string>? ErrorOccurred;
    public event Func<string, string, byte[], Task<AttachmentDto>>? AttachmentUploadRequested;
    public Func<Guid, Task<byte[]>>? AttachmentDownloadRequested { get; set; }
    private readonly Dictionary<Guid, Task<Bitmap?>> _attachmentPreviews = new();
    public event Func<Guid, string, Task<bool>>? EditRequested;
    public event Func<Guid, Task<bool>>? DeleteRequested;
    public event Action? LogoutRequested;

    public event Action<string, bool>? PinChanged;

    public void SetTheme(bool isDark)
    {
        _darkTheme = isDark;
        if (_emojiIcon is not null)
            _emojiIcon.CurrentColor = Color.Parse(isDark ? "#B8ABA4" : "#1F1A18");
        if (_profileMenuIcon is not null)
            _profileMenuIcon.Source = CreateProfileSvgImage(isDark);
    }

    public void SetOwnProfile(string username, string? displayName, string avatarColor, Bitmap? avatarPhoto)
    {
        _username = username;
        FooterText.Text = string.IsNullOrWhiteSpace(displayName) ? _username : displayName;
        FooterText.Foreground = new SolidColorBrush(Color.Parse(avatarColor));
        if (AccountAvatarText.Parent is Grid grid && grid.Parent is Border avatar)
            avatar.Background = new SolidColorBrush(Color.Parse(avatarColor));
        AccountAvatarImage.Source = avatarPhoto;
        AccountAvatarImage.IsVisible = avatarPhoto is not null;
        AccountAvatarText.IsVisible = avatarPhoto is null;
    }

    public void SetPeerProfile(UserProfileDto profile) => UpsertPeerProfile(profile);

    public void UpsertPeerProfile(UserProfileDto profile)
    {
        _peerProfiles[profile.Username] = profile;
        _peerAvatarBitmaps[profile.Username] = profile.AvatarData is { Length: > 0 }
            ? new Bitmap(new MemoryStream(profile.AvatarData))
            : null;

        if (CurrentPeer is not null &&
            string.Equals(CurrentPeer, profile.Username, StringComparison.OrdinalIgnoreCase))
        {
            ApplyPeerHeaderProfile(profile);
            if (_lastHistory.Count > 0)
                SetHistory(_lastHistory, _lastHistoryUsername);
        }

        RefreshUsers();
    }

    private void ApplyPeerHeaderProfile(UserProfileDto profile)
    {
        var color = ParseAvatarBrush(profile.AvatarColor, profile.Username);
        PeerAvatar.Background = color;
        PeerAvatarText.Text = string.IsNullOrWhiteSpace(profile.Username) ? "" : GetInitials(profile.Username);
        TitleText.Text = string.IsNullOrWhiteSpace(profile.DisplayName) ? profile.Username : profile.DisplayName;
        TitleText.Foreground = color;
        var photo = _peerAvatarBitmaps.GetValueOrDefault(profile.Username);
        PeerAvatarImage.Source = photo;
        PeerAvatarImage.IsVisible = photo is not null;
        PeerAvatarText.IsVisible = photo is null;
    }

    private static IBrush ParseAvatarBrush(string? avatarColor, string username)
    {
        if (!string.IsNullOrWhiteSpace(avatarColor) && Color.TryParse(avatarColor, out var parsed))
            return new SolidColorBrush(parsed);
        return GetAvatarBrush(username);
    }

    private Border CreateAvatarBadge(string username, double size, string initials)
    {
        _peerProfiles.TryGetValue(username, out var profile);
        _peerAvatarBitmaps.TryGetValue(username, out var photo);

        var grid = new Grid();
        var letter = new TextBlock
        {
            Text = initials,
            Classes = { "avatar-letter" },
            IsVisible = photo is null
        };
        grid.Children.Add(letter);

        if (photo is not null)
        {
            grid.Children.Add(new Image
            {
                Source = photo,
                Stretch = Stretch.UniformToFill
            });
        }

        return new Border
        {
            Classes = { "avatar" },
            Width = size,
            Height = size,
            ClipToBounds = true,
            Background = ParseAvatarBrush(profile?.AvatarColor, username),
            Child = grid
        };
    }

    public void SetUsers(IReadOnlyList<UserDto> users)
    {
        _users = users;
        _searchResults = null;
        RefreshUsers();
    }

    public void SetRecentUsers(IReadOnlyList<UserDto> users)
    {
        _recentUsers = users;
        RefreshUsers();
    }

    public void SetSearchResults(IReadOnlyList<UserDto> users)
    {
        _searchResults = users;
        RefreshUsers();
    }

    public void SetPinnedUsers(IEnumerable<string> usernames)
    {
        _pinnedUsers.Clear();
        foreach (var username in usernames)
            _pinnedUsers.Add(username);
        RefreshUsers();
    }

    private void RefreshUsers()
    {
        PinnedPanel.Children.Clear();
        RecentPanel.Children.Clear();
        _peerRows.Clear();
        var searchText = SearchBox.Text?.Trim() ?? "";
        var searching = !string.IsNullOrWhiteSpace(searchText);
        var visibleUsers = searching && _searchResults is not null
            ? _searchResults.ToArray()
            : _users.Where(user => string.IsNullOrWhiteSpace(searchText) ||
                user.Username.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                (user.DisplayName?.Contains(searchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (user.Email?.Contains(searchText, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToArray();

        foreach (var user in visibleUsers)
        {
            var row = CreatePeerRow(user);
            _peerRows[user.Username] = row;
            if (_pinnedUsers.Contains(user.Username)) PinnedPanel.Children.Add(row);
        }

        var visibleRecentUsers = searching
            ? visibleUsers.Where(user => !_pinnedUsers.Contains(user.Username))
            : _recentUsers.Where(user => !_pinnedUsers.Contains(user.Username));
        foreach (var user in visibleRecentUsers)
        {
            var row = CreatePeerRow(user);
            _peerRows[user.Username] = row;
            RecentPanel.Children.Add(row);
        }

        EmptyPinnedText.IsVisible = !searching && !_users.Any(user => _pinnedUsers.Contains(user.Username));
        RecentTitleText.Text = searching ? "search results" : "recent";
        EmptyRecentText.Text = searching ? "no users found" : "no recent chats yet";
        EmptyRecentText.IsVisible = !visibleRecentUsers.Any();
        if (CurrentPeer is not null && !_users.Any(user =>
                string.Equals(user.Username, CurrentPeer, StringComparison.OrdinalIgnoreCase)))
            ApplySelectedPeerState(null);
        UpdateSelectionHighlight();
    }

    private Border CreatePeerRow(UserDto user)
    {
        var username = user.Username;
        var avatar = CreateAvatarBadge(username, 36, GetInitials(username));
        var displayName = !string.IsNullOrWhiteSpace(user.DisplayName)
            ? user.DisplayName
            : (_peerProfiles.TryGetValue(username, out var cachedProfile) && !string.IsNullOrWhiteSpace(cachedProfile.DisplayName)
                ? cachedProfile.DisplayName
                : username);
        var name = new TextBlock
        {
            Text = displayName,
            Classes = { "contact-name" }
        };
        var pinButton = new Button
        {
            Classes = { "contact-pin" },
            IsVisible = _pinnedUsers.Contains(username),
            Content = CreatePinIcon()
        };
        if (_pinnedUsers.Contains(username)) pinButton.Classes.Add("pinned");
        pinButton.Click += (_, e) =>
        {
            e.Handled = true;
            TogglePinned(username);
        };

        var content = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("36,*,24"),
            ColumnSpacing = 10,
            Children =
            {
                avatar,
                name,
                pinButton
            }
        };
        Grid.SetColumn(name, 1);
        Grid.SetColumn(pinButton, 2);

        var row = new Border { Child = content, Classes = { "contact-row" }, Padding = new Thickness(10, 9) };
        if (username == CurrentPeer) row.Classes.Add("selected");
        row.PointerEntered += (_, _) =>
        {
            row.Classes.Add("hovered");
            pinButton.IsVisible = true;
            pinButton.Classes.Add("hovered");
        };
        row.PointerExited += (_, _) =>
        {
            row.Classes.Remove("hovered");
            pinButton.Classes.Remove("hovered");
            pinButton.IsVisible = _pinnedUsers.Contains(username);
        };
        row.PointerPressed += (_, e) =>
        {
            if (!e.Handled) SelectPeer(username, notify: true);
        };
        return row;
    }

    private void TogglePinned(string username)
    {
        var pinned = !_pinnedUsers.Contains(username);
        if (pinned) _pinnedUsers.Add(username);
        else _pinnedUsers.Remove(username);
        PinChanged?.Invoke(username, pinned);
        RefreshUsers();
        if (CurrentPeer is not null) ApplySelectedPeerState(CurrentPeer);
    }

    private static SvgControl CreatePinIcon() => new SvgControl(new Uri("avares://UChat.App/"))
    {
        Path = "/Assets/Icons/pin.svg",
        Width = 14,
        Height = 14,
        Classes = { "pin-icon" }
    };

    private static SvgControl CreateLogoutIcon() => new SvgControl(new Uri("avares://UChat.App/"))
    {
        Path = "/Assets/Icons/log-out.svg",
        Width = 16,
        Height = 16,
        Classes = { "account-menu-icon", "logout-menu-icon" }
    };

    private static Image CreateProfileIcon(bool isDark) => new()
    {
        Source = CreateProfileSvgImage(isDark),
        Width = 16,
        Height = 16,
        Classes = { "account-menu-icon" }
    };

    private static SvgImage CreateProfileSvgImage(bool isDark)
    {
        var fill = isDark ? "#B8ABA4" : "#1F1A18";
        var source = SvgSource.Load(
            "avares://UChat.App/Assets/Icons/profile.svg",
            new Uri("avares://UChat.App/"));
        source.ReLoad(new SvgParameters(null, $".profile-fill {{ fill: {fill}; }}"));
        return new SvgImage { Source = source };
    }

    private void SetAccountMenuExpanded(bool expanded)
    {
        var chevron = AccountMenuButton.Content as Control;
        if (chevron is not null)
            chevron.RenderTransform = new RotateTransform(expanded ? 180 : 0);
    }

    private static StackPanel CreateMenuItemHeader(Control icon, string label) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 10,
        Children =
        {
            icon,
            new TextBlock { Text = label, Classes = { "account-menu-label" }, VerticalAlignment = VerticalAlignment.Center }
        }
    };
    private static string GetInitials(string username)
    {
        var words = username.Split([' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 1) return string.Concat(words[0][0], words[1][0]).ToUpperInvariant();
        var letters = new string(username.Where(char.IsLetterOrDigit).Take(2).ToArray());
        return letters.ToUpperInvariant();
    }

    public static string GetAvatarColor(string username)
    {
        var colors = new[] { "#D98F93", "#8FB492", "#8AAFC9", "#AA98C9", "#C69D71" };
        var index = Math.Abs(username.Aggregate(0, (sum, character) => sum + character)) % colors.Length;
        return colors[index];
    }

    private static Avalonia.Media.IBrush GetAvatarBrush(string username) =>
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(GetAvatarColor(username)));

    public void SelectPeer(string? username, bool notify = false)
    {
        var changed = !string.Equals(CurrentPeer, username, StringComparison.Ordinal);
        ApplySelectedPeerState(username);
        UpdateSelectionHighlight();
        if (notify && username is not null)
        {
            if (changed) MessagesPanel.Children.Clear();
            PeerSelected?.Invoke(username);
        }
    }

    public void SetStatus(string message, bool connected = true)
    {
        _connected = connected;
        StatusText.Text = connected ? "online" : "offline";
        AccountStatusText.Text = connected ? "online" : "offline";
        PresenceDot.Classes.Remove("offline");
        if (!connected) PresenceDot.Classes.Add("offline");
        var hasPeer = CurrentPeer is not null;
        ComposerBox.IsEnabled = hasPeer;
        SendButton.IsEnabled = hasPeer;
        AttachmentButton.IsEnabled = hasPeer;
        EmojiButton.IsEnabled = hasPeer;
    }

    public void SetBusy(bool busy) => BusyIndicator.IsVisible = busy;

    public void SetHistory(IReadOnlyList<MessageDto> history, string currentUsername)
    {
        _lastHistory = history;
        _lastHistoryUsername = currentUsername;
        MessagesPanel.Children.Clear();
        DateTime? previousDate = null;
        var today = DateTime.Now.Date;
        foreach (var message in history.OrderBy(item => item.SentAt))
        {
            var messageDate = message.SentAt.ToLocalTime().Date;
            if (previousDate != messageDate)
            {
                MessagesPanel.Children.Add(CreateDateSeparator(messageDate, today));
                previousDate = messageDate;
            }

            var mine = string.Equals(message.From, currentUsername, StringComparison.OrdinalIgnoreCase);
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left
            };

            if (!mine)
            {
                var initials = message.From.Length > 0 ? message.From[..1].ToLowerInvariant() : "";
                var msgAvatar = CreateAvatarBadge(message.From, 36, initials);
                msgAvatar.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom;
                row.Children.Add(msgAvatar);
            }

            var messageColumn = new StackPanel { Spacing = 4, MaxWidth = 560 };
            var body = new StackPanel { Spacing = 4, MaxWidth = 540 };
            if (!string.IsNullOrWhiteSpace(message.Text))
                body.Children.Add(new TextBlock { Text = message.Text, Classes = { "msg-text" } });
            if (message.Attachments is { Length: > 0 })
            {
                foreach (var attachment in message.Attachments)
                    body.Children.Add(CreateAttachmentCard(attachment));
            }

            if (mine)
            {
                var editButton = new Button { Classes = { "message-action-btn", "message-edit" } };
                editButton.Click += async (_, _) => await EditMessageAsync(message);
                var deleteButton = new Button { Classes = { "message-action-btn", "message-delete" } };
                deleteButton.Click += async (_, _) =>
                {
                    if (DeleteRequested is not null)
                        await DeleteRequested.Invoke(message.Id);
                };
                var meta = new StackPanel
                {
                    Classes = { "message-meta" },
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    MinHeight = 28,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = message.SentAt.ToLocalTime().ToString("HH:mm"),
                            Classes = { "msg-time" },
                            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                            Margin = new Thickness(0, 0, 4, 0)
                        },
                        editButton,
                        deleteButton
                    }
                };
                messageColumn.Children.Add(new Border { Child = body, Classes = { "bubble", "mine" } });
                messageColumn.Children.Add(meta);
            }
            else
            {
                messageColumn.Children.Add(new Border { Child = body, Classes = { "bubble", "peer" } });
                messageColumn.Children.Add(new TextBlock
                {
                    Text = message.SentAt.ToLocalTime().ToString("HH:mm"),
                    Classes = { "msg-time" },
                    MinHeight = 28
                });
            }

            row.Children.Add(messageColumn);
            MessagesPanel.Children.Add(row);
        }
        ThreadScrollViewer.ScrollToEnd();
    }

    private static Control CreateDateSeparator(DateTime date, DateTime today)
    {
        var label = date == today ? "today" : date == today.AddDays(-1) ? "yesterday" : date.ToString("MMMM d").ToLowerInvariant();
        var leftLine = new Border { Height = 1, Background = new SolidColorBrush(Color.Parse("#808080")), VerticalAlignment = VerticalAlignment.Center };
        var text = new TextBlock { Text = label, Classes = { "mono-title", "muted" }, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        var rightLine = new Border { Height = 1, Background = new SolidColorBrush(Color.Parse("#808080")), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 1);
        Grid.SetColumn(rightLine, 2);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,*"),
            ColumnSpacing = 14,
            Margin = new Thickness(6, 6, 6, 14),
            Children = { leftLine, text, rightLine }
        };
    }

    private async Task EditMessageAsync(MessageDto message)
    {
        if (EditRequested is null || TopLevel.GetTopLevel(this) is not Window owner) return;

        var editor = new TextBox
        {
            Text = message.Text,
            AcceptsReturn = true,
            MinHeight = 90,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap
        };
        var saveButton = new Button { Content = "Save", Classes = { "primary-btn" } };
        var cancelButton = new Button { Content = "Cancel", Classes = { "secondary-btn" } };
        var dialog = new Window
        {
            Title = "Edit message",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = "Edit your message" },
                    editor,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelButton, saveButton }
                    }
                }
            }
        };

        saveButton.Click += (_, _) => dialog.Close(true);
        cancelButton.Click += (_, _) => dialog.Close(false);
        if (await dialog.ShowDialog<bool>(owner) && !string.IsNullOrWhiteSpace(editor.Text))
            await EditRequested.Invoke(message.Id, editor.Text.Trim());
    }

    private void UpdateSelectionHighlight()
    {
        foreach (var (name, row) in _peerRows)
        {
            row.Classes.Remove("selected");
            if (name == CurrentPeer)
                row.Classes.Add("selected");
        }
    }

    private void ApplySelectedPeerState(string? username)
    {
        CurrentPeer = username;
        TitleText.Text = username ?? "";
        PeerAvatarText.Text = string.IsNullOrWhiteSpace(username) ? "" : GetInitials(username);
        var fallbackAvatarBrush = username is null ? Brushes.Transparent : GetAvatarBrush(username);
        PeerAvatar.Background = fallbackAvatarBrush;
        TitleText.Foreground = fallbackAvatarBrush;
        PeerAvatarImage.Source = null;
        PeerAvatarImage.IsVisible = false;
        PeerAvatarText.IsVisible = username is not null;
        if (username is not null && _peerProfiles.TryGetValue(username, out var cached))
            ApplyPeerHeaderProfile(cached);
        var hasPeer = username is not null;
        PeerPinButton.IsEnabled = hasPeer;
        PeerPinButton.Classes.Remove("pinned");
        if (hasPeer && _pinnedUsers.Contains(username!)) PeerPinButton.Classes.Add("pinned");
        // HTTP message sending does not depend on the SignalR live-update connection.
        // Keep the composer available and let ApiClient show the actual HTTP error if offline.
        ComposerBox.IsEnabled = hasPeer;
        SendButton.IsEnabled = hasPeer;
        AttachmentButton.IsEnabled = hasPeer;
        EmojiButton.IsEnabled = hasPeer;
        if (!hasPeer) MessagesPanel.Children.Clear();
    }

    public Task RetryCurrentMessageAsync() => SendCurrentMessageAsync();

    private async Task SendCurrentMessageAsync()
    {
        var text = ComposerBox.Text?.Trim();
        if ((string.IsNullOrEmpty(text) && _selectedFiles.Count == 0) || CurrentPeer is null || SendRequested is null) return;

        try
        {
            var attachmentIds = new List<Guid>();
            foreach (var file in _selectedFiles)
            {
                await using var source = await file.OpenReadAsync();
                using var buffer = new MemoryStream();
                await source.CopyToAsync(buffer);
                if (AttachmentUploadRequested is null)
                    throw new InvalidOperationException("File upload is not connected yet.");
                var attachment = await AttachmentUploadRequested(file.Name, GetContentType(file.Name), buffer.ToArray());
                attachmentIds.Add(attachment.Id);
            }

            var request = new SendMessageRequest(
                CurrentPeer,
                null,
                string.IsNullOrWhiteSpace(text) ? null : text,
                attachmentIds.Count == 0 ? null : attachmentIds.ToArray());
            if (await SendRequested.Invoke(request))
            {
                ComposerBox.Text = "";
                _selectedFiles.Clear();
                AttachmentPreviewText.Text = "";
                AttachmentPreviewText.IsVisible = false;
            }
        }
        catch (Exception exception)
        {
            ErrorOccurred?.Invoke("failed to send message", exception.Message);
        }
    }

    private async Task ChooseAttachmentsAsync()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Files") { Patterns = ["*"] }]
        });
        if (files.Count == 0) return;

        foreach (var file in files)
        {
            if (_selectedFiles.All(selected => selected.Name != file.Name))
                _selectedFiles.Add(file);
        }
        AttachmentPreviewText.Text = "attached: " + string.Join(", ", _selectedFiles.Select(file => file.Name));
        AttachmentPreviewText.IsVisible = true;
    }

    private void ShowEmojiMenu()
    {
        var menu = new ContextMenu();
        foreach (var emoji in new[] { "😀", "🙂", "😂", "❤️", "👍", "🎉", "😢", "🔥" })
        {
            var item = new MenuItem { Header = emoji };
            item.Click += (_, _) =>
            {
                ComposerBox.Text += emoji;
                ComposerBox.Focus();
                ComposerBox.CaretIndex = ComposerBox.Text?.Length ?? 0;
            };
            menu.Items.Add(item);
        }
        menu.Open(EmojiButton);
    }

    private static string GetContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".mp4" => "video/mp4",
        ".webm" => "video/webm",
        ".pdf" => "application/pdf",
        ".txt" => "text/plain",
        _ => "application/octet-stream"
    };

    private Control CreateAttachmentCard(AttachmentDto attachment)
    {
        var image = attachment.ContentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true
            || GetContentType(attachment.FileName).StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        var glyph = new Avalonia.Controls.Shapes.Path
        {
            Data = StreamGeometry.Parse(image
                ? "M2.667 10.667L6 7.333L8.667 10L10 8.667L13.333 12 M10.667 5.333L10.674 5.333 M3.334 2.667H12.667Q13.333 2.667 13.333 3.334V12.667Q13.333 13.333 12.667 13.333H3.334Q2.667 13.333 2.667 12.667V3.334Q2.667 2.667 3.334 2.667Z"
                : "M21.25 13.75L16.75 9.25H11.5Q10.75 9.25 10.75 10V22Q10.75 22.75 11.5 22.75H20.5Q21.25 22.75 21.25 22V13.75Z M16.75 9.25V13.75H21.25 M13 16.75H19 M13 19.75H17.5"),
            StrokeThickness = image ? 1.17 : 1.31,
            Width = 18,
            Height = 18,
            Stretch = Stretch.Uniform,
            Classes = { "attachment-glyph" }
        };
        var icon = new Border
        {
            Width = 32,
            Height = 32,
            Classes = { "attachment-icon" },
            Child = new Viewbox { Width = 18, Height = 18, Child = glyph }
        };
        var labels = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = attachment.FileName, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = FormatAttachmentSize(attachment.Size), FontSize = 10, Classes = { "muted" } }
            }
        };
        var download = new Button
        {
            Width = 30,
            Height = 30,
            Classes = { "attachment-download" },
            Content = new Avalonia.Controls.Shapes.Path
            {
                Data = StreamGeometry.Parse("M8 2V11 M4.5 7.5L8 11L11.5 7.5 M2 12V14H14V12"),
                Width = 16,
                Height = 16,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.5,
                Classes = { "attachment-glyph" }
            }
        };
        ToolTip.SetTip(download, "save attachment");
        download.Click += async (_, _) => await SaveAttachmentAsync(attachment, download);
        Grid.SetColumn(labels, 1);
        Grid.SetColumn(download, 2);
        var footer = new Grid
        {
            Height = 48,
            Margin = new Thickness(8, 0),
            ColumnDefinitions = new ColumnDefinitions("32,*,30"),
            ColumnSpacing = 8,
            Children = { icon, labels, download }
        };
        var stack = new StackPanel();
        if (image)
        {
            var preview = new Image { Width = 280, Height = 160, Stretch = Stretch.Uniform };
            var previewArea = new Border
            {
                Width = 280,
                Height = 160,
                Child = preview,
                Classes = { "attachment-icon" },
                CornerRadius = new CornerRadius(0)
            };
            stack.Children.Add(previewArea);
            _ = LoadAttachmentPreviewAsync(attachment.Id, preview, previewArea);
        }
        stack.Children.Add(footer);
        return new Border { Classes = { "attachment-card" }, MaxWidth = 320, Child = stack };
    }

    private async Task LoadAttachmentPreviewAsync(Guid id, Image image, Border area)
    {
        if (AttachmentDownloadRequested is null) { area.IsVisible = false; return; }
        if (!_attachmentPreviews.TryGetValue(id, out var task))
        {
            task = FetchPreviewAsync(id);
            _attachmentPreviews[id] = task;
        }
        var bitmap = await task;
        if (bitmap is null) { area.IsVisible = false; _attachmentPreviews.Remove(id); }
        else image.Source = bitmap;
    }

    private async Task<Bitmap?> FetchPreviewAsync(Guid id)
    {
        try
        {
            var bytes = await AttachmentDownloadRequested!(id);
            using var stream = new MemoryStream(bytes, writable: false);
            return new Bitmap(stream);
        }
        catch { return null; }
    }

    private async Task SaveAttachmentAsync(AttachmentDto attachment, Button button)
    {
        if (AttachmentDownloadRequested is null || TopLevel.GetTopLevel(this) is not { } topLevel) return;
        button.IsEnabled = false;
        try
        {
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save attachment",
                SuggestedFileName = attachment.FileName
            });
            if (file is null) return;
            var bytes = await AttachmentDownloadRequested(attachment.Id);
            await using var stream = await file.OpenWriteAsync();
            await stream.WriteAsync(bytes);
        }
        catch (Exception ex) { ErrorOccurred?.Invoke("failed to save attachment", ex.Message); }
        finally { button.IsEnabled = true; }
    }

    private static string FormatAttachmentSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} KB",
        _ => $"{bytes / (1024d * 1024):0.#} MB"
    };
}