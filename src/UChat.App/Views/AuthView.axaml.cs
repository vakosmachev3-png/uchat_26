using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using UChat.Desktop.Services;
using UChat.Protocol.Contracts;

namespace UChat.Desktop.Views;

/// <summary>Authentication screen. It raises credentials and delegates all auth work to the window/API layer.</summary>
public sealed partial class AuthView : UserControl
{
    public AuthView() => InitializeComponent();

    private readonly Func<CredentialsRequest, bool, Task<AuthResponse>> _submit = null!;
    private bool _registerMode;

    public AuthView(Func<CredentialsRequest, bool, Task<AuthResponse>> submit)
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
        SubmitButton.Content = _registerMode ? "Зареєструватися" : "Увійти";
        ToggleButton.Content = _registerMode ? "Уже є акаунт? Увійти" : "Створити новий акаунт";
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
            return "Користувач із таким ім’ям уже існує.";
        if (lower.Contains("invalid username or password") || lower.Contains("invalid credentials"))
            return "Невірне ім’я користувача або пароль.";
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
            ErrorText.Text = "Введіть ім’я користувача і пароль.";
            return;
        }

        if (emptyUser)
        {
            ErrorText.Text = "Введіть ім’я користувача.";
            return;
        }

        if (emptyPass)
        {
            ErrorText.Text = "Введіть пароль.";
            return;
        }

        if (_registerMode && password.Length < 8)
        {
            ErrorText.Text = "Пароль має містити щонайменше 8 символів.";
            return;
        }

        SetControlsEnabled(false);
        try { Authenticated?.Invoke(await _submit(new CredentialsRequest(username, password), _registerMode)); }
        catch (ApiException ex) { ErrorText.Text = FormatAuthErrorMessage(ex.Message); }
        catch (Exception ex) { ErrorText.Text = $"Сервер недоступний: {ex.Message}"; }
        finally { SetControlsEnabled(true); }
    }

    public event Action<AuthResponse>? Authenticated;
}