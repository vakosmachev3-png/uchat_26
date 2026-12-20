using System;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace UChat.App.Views;

public sealed partial class UserProfileView : UserControl
{
    public UserProfileView()
    {
        InitializeComponent();
        BackButton.Click += (_, _) => BackRequested?.Invoke();
        EditButton.Click += (_, _) => EditRequested?.Invoke();
    }

    public event Action? BackRequested;
    public event Action? EditRequested;

    public void SetBackLabel(string text) => BackLabel.Text = text;

    public void SetProfile(string username, string? displayName = null, string? bio = null, string? email = null, string avatarColor = "#FFCDCD", Bitmap? avatarPhoto = null, bool isOwnProfile = true)
    {
        ProfileTitle.Text = isOwnProfile ? "your profile" : "profile";
        ProfileSubtitle.IsVisible = isOwnProfile;
        UsernameText.Text = username;
        DisplayNameText.Text = string.IsNullOrWhiteSpace(displayName) ? username : displayName;
        DisplayNameText.Foreground = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(avatarColor));
        AvatarText.Text = GetInitials(username);
        var avatarBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(avatarColor));
        AvatarFrame.Background = avatarBrush;
        AvatarImage.Source = avatarPhoto;
        AvatarImage.IsVisible = avatarPhoto is not null;
        AvatarText.IsVisible = avatarPhoto is null;
        BioText.Text = bio ?? "";
        var hasEmail = !string.IsNullOrWhiteSpace(email);
        EmailLabel.IsVisible = hasEmail;
        EmailText.Text = hasEmail ? email! : "there is nothing to look at...";
        AboutSection.IsVisible = !string.IsNullOrWhiteSpace(bio);
        AccountDetailsPanel.IsVisible = true;
        EditButton.IsVisible = isOwnProfile;
    }

    private static string GetInitials(string name)
    {
        var parts = name.Split([' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1
            ? string.Concat(parts[0][0], parts[1][0]).ToUpperInvariant()
            : name[..Math.Min(2, name.Length)].ToUpperInvariant();
    }
}
