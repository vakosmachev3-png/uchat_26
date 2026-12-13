using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using UChat.Protocol.Contracts;

namespace UChat.Desktop.Views;

/// <summary>Messenger presentation: draws the roster and messages and raises user actions.</summary>
public sealed partial class MessengerView : UserControl
{
    private readonly Dictionary<string, Button> _peerButtons = new(StringComparer.Ordinal);
    private IReadOnlyList<string> _userNames = [];

    public MessengerView() => InitializeComponent();

    public MessengerView(string username, string serverAddress)
    {
        InitializeComponent();

        FooterText.Text = $"Увійшли як {username} · сервер {serverAddress}";

        LogoutButton.Click += (_, _) => LogoutRequested?.Invoke();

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
    public event Action<string>? PeerSelected;
    public event Func<string, Task<bool>>? SendRequested;
    public event Action? LogoutRequested;

    public void SetUsers(IReadOnlyList<string> usernames)
    {
        _userNames = usernames;
        UsersPanel.Children.Clear();
        _peerButtons.Clear();

        if (_userNames.Count == 0)
        {
            UsersPanel.Children.Add(new TextBlock
            {
                Text = "Поки що немає інших користувачів",
                Classes = { "empty-roster" }
            });
            ApplySelectedPeerState(null);
            return;
        }

        foreach (var username in _userNames)
        {
            var name = username;
            var initial = string.IsNullOrEmpty(name) ? "?" : name[..1].ToUpperInvariant();
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children =
                {
                    new Border
                    {
                        Classes = { "avatar" },
                        Child = new TextBlock
                        {
                            Text = initial,
                            Classes = { "avatar-letter" }
                        }
                    },
                    new TextBlock
                    {
                        Text = name,
                        Classes = { "contact-name" }
                    }
                }
            };

            var button = new Button
            {
                Content = row,
                Classes = { "contact-btn" }
            };
            if (name == CurrentPeer)
                button.Classes.Add("selected");

            button.Click += (_, _) => SelectPeer(name, notify: true);
            _peerButtons[name] = button;
            UsersPanel.Children.Add(button);
        }

        if (CurrentPeer is not null && !_userNames.Contains(CurrentPeer)) ApplySelectedPeerState(null);
        else UpdateSelectionHighlight();
    }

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
        StatusText.Text = message;
        StatusText.Classes.Remove("status-ok");
        StatusText.Classes.Remove("status-warn");
        StatusText.Classes.Add(connected ? "status-ok" : "status-warn");
    }

    public void SetHistory(IReadOnlyList<ChatMessage> history, string currentUsername)
    {
        MessagesPanel.Children.Clear();
        foreach (var message in history)
        {
            var mine = string.Equals(message.From, currentUsername, StringComparison.OrdinalIgnoreCase);
            var body = new StackPanel { Spacing = 4, MaxWidth = 540 };
            if (!mine)
                body.Children.Add(new TextBlock { Text = message.From, Classes = { "msg-sender" } });
            body.Children.Add(new TextBlock { Text = message.Text, Classes = { "msg-text" } });
            body.Children.Add(new TextBlock { Text = message.SentAt.ToLocalTime().ToString("HH:mm"), Classes = { "msg-time" } });

            var bubble = new Border { Child = body, Classes = { "bubble" } };
            bubble.Classes.Add(mine ? "mine" : "peer");
            MessagesPanel.Children.Add(bubble);
        }
    }

    private void UpdateSelectionHighlight()
    {
        foreach (var (name, button) in _peerButtons)
        {
            button.Classes.Remove("selected");
            if (name == CurrentPeer)
                button.Classes.Add("selected");
        }
    }

    private void ApplySelectedPeerState(string? username)
    {
        CurrentPeer = username;
        TitleText.Text = username ?? (_userNames.Count == 0 ? "Поки що тут тихо" : "Обери діалог");
        var hasPeer = username is not null;
        ComposerBox.IsEnabled = hasPeer;
        SendButton.IsEnabled = hasPeer;
        if (!hasPeer) MessagesPanel.Children.Clear();
    }

    private async Task SendCurrentMessageAsync()
    {
        var text = ComposerBox.Text?.Trim();
        if (string.IsNullOrEmpty(text) || CurrentPeer is null || SendRequested is null) return;
        if (await SendRequested.Invoke(text)) ComposerBox.Text = "";
    }
}