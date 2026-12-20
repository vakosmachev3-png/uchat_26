using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using UChat.Protocol.Client;
using UChat.Protocol.Contracts;

namespace UChat.App.Views;

/// <summary>Authentication screen. It raises credentials and delegates all auth work to the window/API layer.</summary>
public sealed partial class AuthView : UserControl
{
    public AuthView() => InitializeComponent();

    private readonly Func<string, string, bool, Task<AuthResponse>> _submit = null!;
    private bool _registerMode;
    public event Action<string, string>? ErrorOccurred;

    public AuthView(Func<string, string, bool, Task<AuthResponse>> submit)
    {
        InitializeComponent();
        _submit = submit;

        ToggleButton.Click += (_, _) =>
        {
            _registerMode = !_registerMode;
            ErrorText.Text = "";
            RefreshModeLabels();
        };

        SubmitButton.Click += async (_, _) => await SubmitCredentialsAsync();
        UsernameBox.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await SubmitCredentialsAsync(); };
        PasswordBox.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await SubmitCredentialsAsync(); };
        UsernameBox.TextChanged += (_, _) => { if (!string.IsNullOrEmpty(ErrorText.Text)) ErrorText.Text = ""; };
        PasswordBox.TextChanged += (_, _) => { if (!string.IsNullOrEmpty(ErrorText.Text)) ErrorText.Text = ""; };

        RefreshModeLabels();
    }

    private void RefreshModeLabels()
    {
        HeaderTitle.Text = _registerMode ? "sign up" : "sign in";
        HeaderSubtitle.Text = _registerMode
            ? "create an account to start chatting."
            : "log in to pick up your conversations.";
        SubmitButton.Content = _registerMode ? "sign up" : "log in";
        ModePrompt.Text = _registerMode ? "already have an account?" : "new to uchat?";
        ToggleButton.Content = _registerMode ? "log in" : "sign up";
    }

    private void SetControlsEnabled(bool enabled)
    {
        SubmitButton.IsEnabled = enabled;
        ToggleButton.IsEnabled = enabled;
        UsernameBox.IsEnabled = enabled;
        PasswordBox.IsEnabled = enabled;
    }

    private static string FormatAuthErrorMessage(string message)
    {
        var lower = message.ToLowerInvariant();
        if (lower.Contains("already taken") || lower.Contains("already exists") || lower.Contains("exists"))
            return "A user with this username already exists.";
        if (lower.Contains("invalid username or password") || lower.Contains("invalid credentials"))
            return "Invalid username or password.";
        return message;
    }

    private async Task SubmitCredentialsAsync()
    {
        var username = (UsernameBox.Text ?? "").Trim();
        var password = PasswordBox.Text ?? "";
        ErrorText.Text = "";

        var emptyUser = string.IsNullOrWhiteSpace(username);
        var emptyPass = string.IsNullOrEmpty(password);

        if (emptyUser && emptyPass)
        {
            ShowError("enter a username and password.");
            return;
        }

        if (emptyUser)
        {
            ShowError("enter a username.");
            return;
        }

        if (emptyPass)
        {
            ShowError("enter a password.");
            return;
        }

        if (_registerMode && password.Length < 8)
        {
            ShowError("password must be at least 8 characters long.");
            return;
        }

        SetControlsEnabled(false);
        try
        {
            var session = await _submit(username, password, _registerMode);
            Authenticated?.Invoke(session);
        }
        catch (ApiException ex) { ShowError(FormatAuthErrorMessage(ex.Message)); }
        catch (Exception ex) { ShowError($"server unavailable: {ex.Message}"); }
        finally { SetControlsEnabled(true); }
    }

    public event Action<AuthResponse>? Authenticated;

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorOccurred?.Invoke(_registerMode ? "failed to sign up" : "failed to log in", message);
    }
}
