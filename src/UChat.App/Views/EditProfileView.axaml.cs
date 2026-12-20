using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using SvgControl = global::Avalonia.Svg.Skia.Svg;

namespace UChat.App.Views;

public sealed record ProfileEditData(
    string Username,
    string DisplayName,
    string Email,
    string Bio,
    string AvatarColor,
    Bitmap? AvatarPhoto
);

public sealed partial class EditProfileView : UserControl
{
    private string _avatarColor = "#FFCDCD";
    public event Action<string, string>? ErrorOccurred;

    public EditProfileView() : this("", null, null, null)
    {
    }

    public EditProfileView(string username, string? displayName = null, string? bio = null, Bitmap? avatarPhoto = null)
        : this(username, displayName, bio, null, "#FFCDCD", avatarPhoto)
    {
    }

    public EditProfileView(string username, string? displayName, string? bio, string? email, string avatarColor, Bitmap? avatarPhoto)
    {
        InitializeComponent();
        var names = (displayName ?? username).Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        FirstNameBox.Text = names.Length > 0 ? names[0] : "";
        LastNameBox.Text = names.Length > 1 ? names[1] : "";
        UsernameBox.Text = username;
        EmailBox.Text = email ?? "";
        BioBox.Text = bio ?? "";
        _avatarColor = avatarColor;
        AvatarFrame.Background = new SolidColorBrush(Color.Parse(avatarColor));
        AvatarText.Text = GetInitials(username);
        if (avatarPhoto is not null)
        {
            AvatarImage.Source = avatarPhoto;
            AvatarImage.IsVisible = true;
            AvatarText.IsVisible = false;
        }

        CancelButton.Click += (_, _) => CancelRequested?.Invoke();
        DiscardButton.Click += (_, _) => CancelRequested?.Invoke();
        UploadButton.Click += async (_, _) => await ChoosePhotoAsync();
        RemovePhotoButton.Content = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new SvgControl(new Uri("avares://UChat.App/"))
                {
                    Path = "/Assets/Icons/trash.svg",
                    Width = 14,
                    Height = 14
                },
                new TextBlock { Text = "remove photo", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }
            }
        };
        RemovePhotoButton.Click += (_, _) =>
        {
            AvatarImage.Source = null;
            AvatarImage.IsVisible = false;
            AvatarText.IsVisible = true;
        };
        SaveButton.Click += async (_, _) =>
        {
            var display = string.Join(" ", new[] { FirstNameBox.Text?.Trim(), LastNameBox.Text?.Trim() }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            var data = new ProfileEditData(
                UsernameBox.Text?.Trim() ?? "",
                display,
                EmailBox.Text?.Trim() ?? "",
                BioBox.Text?.Trim() ?? "",
                _avatarColor,
                AvatarImage.Source as Bitmap);
            if (string.IsNullOrWhiteSpace(data.Username))
            {
                ErrorText.Text = "username is required.";
                ErrorOccurred?.Invoke("failed to save profile", ErrorText.Text);
                return;
            }

            ErrorText.IsVisible = false;
            if (SaveRequested is not null && !await SaveRequested.Invoke(data))
            {
                ErrorText.Text = "could not save profile.";
                ErrorOccurred?.Invoke("failed to save profile", ErrorText.Text);
            }
        };

        RoseButton.Click += (_, _) => SelectAvatarColor(RoseButton);
        SageButton.Click += (_, _) => SelectAvatarColor(SageButton);
        MistButton.Click += (_, _) => SelectAvatarColor(MistButton);
        LilacButton.Click += (_, _) => SelectAvatarColor(LilacButton);
        SandButton.Click += (_, _) => SelectAvatarColor(SandButton);
    }

    public event Action? CancelRequested;
    public event Func<ProfileEditData, System.Threading.Tasks.Task<bool>>? SaveRequested;

    private async System.Threading.Tasks.Task ChoosePhotoAsync()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;
        try
        {
            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp"] }
                ]
            });
            if (files.Count == 0) return;

            await using var stream = await files[0].OpenReadAsync();
            AvatarImage.Source = new Bitmap(stream);
            AvatarImage.IsVisible = true;
            AvatarText.IsVisible = false;
        }
        catch (Exception exception)
        {
            ErrorOccurred?.Invoke("failed to add profile photo", exception.Message);
        }
    }

    private void SelectAvatarColor(Button button)
    {
        if (button.Tag is not string color) return;
        _avatarColor = color;
        AvatarFrame.Background = new SolidColorBrush(Color.Parse(color));
    }

    private static string GetInitials(string name)
    {
        var parts = name.Split([' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1
            ? string.Concat(parts[0][0], parts[1][0]).ToUpperInvariant()
            : name[..Math.Min(2, name.Length)].ToUpperInvariant();
    }
}
