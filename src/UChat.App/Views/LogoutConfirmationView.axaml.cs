using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace UChat.App.Views;

public sealed partial class LogoutConfirmationView : UserControl
{
    public LogoutConfirmationView()
    {
        InitializeComponent();
        KeyDown += OnKeyDown;
        AttachedToVisualTree += (_, _) => Focus();
    }

    public event Action? CancelRequested;
    public event Action? ConfirmRequested;

    private void OnCancelClick(object? sender, RoutedEventArgs e) => CancelRequested?.Invoke();

    private void OnConfirmClick(object? sender, RoutedEventArgs e) => ConfirmRequested?.Invoke();

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelRequested?.Invoke();
        }
    }
}
