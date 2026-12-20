using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using SvgControl = global::Avalonia.Svg.Skia.Svg;

namespace UChat.App.Views;

public sealed partial class ToastView : UserControl
{
    private readonly Func<Task>? _retry;
    private readonly DispatcherTimer _dismissTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _removeTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _isDismissing;

    public ToastView(string title, string message, Func<Task>? retry = null)
    {
        InitializeComponent();
        _retry = retry;
        TitleText.Text = title;
        MessageText.Text = message;
        RetryButton.IsVisible = retry is not null;
        AlertIconHost.Children.Add(CreateIcon("warning.svg", 17));
        DismissButton.Content = CreateIcon("close.svg", 14);
        DismissButton.Click += (_, _) => Dismiss();
        RetryButton.Click += async (_, _) =>
        {
            Dismiss();
            if (_retry is not null) await _retry();
        };
        _dismissTimer.Tick += (_, _) => Dismiss();
        _removeTimer.Tick += (_, _) =>
        {
            _removeTimer.Stop();
            DismissRequested?.Invoke();
        };
        AttachedToVisualTree += (_, _) => Opacity = 1;
        _dismissTimer.Start();
    }

    public event Action? DismissRequested;

    public void DismissToast() => Dismiss();

    private void Dismiss()
    {
        if (_isDismissing) return;
        _isDismissing = true;
        _dismissTimer.Stop();
        Opacity = 0;
        _removeTimer.Start();
    }

    private static SvgControl CreateIcon(string fileName, double size) => new(new Uri("avares://UChat.App/"))
    {
        Path = $"/Assets/Icons/{fileName}",
        Width = size,
        Height = size,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };
}
