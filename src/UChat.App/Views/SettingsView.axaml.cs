using System;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace UChat.App.Views;

public sealed partial class SettingsView : UserControl
{
    public SettingsView() : this("", null)
    {
    }

    public SettingsView(string username, string? displayName = null, string? avatarColor = null, Bitmap? avatarPhoto = null)
    {
        InitializeComponent();
        var accountUsername = username?.Trim() ?? "";
        var accountName = string.IsNullOrWhiteSpace(displayName) ? accountUsername : displayName.Trim();
        var color = string.IsNullOrWhiteSpace(avatarColor)
          ? MessengerView.GetAvatarColor(accountUsername)
          : avatarColor;
        AccountDisplayName.Text = accountName;
        AccountUsername.Text = string.IsNullOrWhiteSpace(accountUsername) ? "" : $"@{accountUsername}";
        AccountAvatarText.Text = GetInitials(string.IsNullOrWhiteSpace(accountUsername) ? accountName : accountUsername);
        var avatarBrush = new SolidColorBrush(Color.Parse(color));
        AccountDisplayName.Foreground = avatarBrush;
        AccountAvatar.Background = avatarBrush;
        AccountAvatarColorFill.Background = avatarBrush;
        AccountAvatarColorFill.IsVisible = avatarPhoto is null;
        AccountAvatarImage.Source = avatarPhoto;
        AccountAvatarImage.IsVisible = avatarPhoto is not null;
        AccountAvatarText.IsVisible = avatarPhoto is null;
        BackButton.Click += (_, _) => BackRequested?.Invoke();
        ProfileButton.Click += (_, _) => ProfileRequested?.Invoke();
        LightButton.IsCheckedChanged += (_, _) =>
        {
            if (LightButton.IsChecked == true)
                ThemeRequested?.Invoke(false);
        };
        DarkButton.IsCheckedChanged += (_, _) =>
        {
            if (DarkButton.IsChecked == true)
                ThemeRequested?.Invoke(true);
        };
        LogoutButton.Click += (_, _) => LogoutRequested?.Invoke();
    }

    public event Action? BackRequested;
    public event Action? ProfileRequested;
    public event Action<bool>? ThemeRequested;
    public event Action? LogoutRequested;

    public void SetTheme(bool isDark)
    {
        LightButton.IsChecked = !isDark;
        DarkButton.IsChecked = isDark;
    }

    private static string GetInitials(string username)
    {
        if (string.IsNullOrWhiteSpace(username)) return "";
        var words = username.Split([' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 1
          ? string.Concat(words[0][0], words[1][0]).ToUpperInvariant()
          : username[..Math.Min(2, username.Length)].ToUpperInvariant();
    }
}
