using Avalonia;
using Avalonia.Headless;
using UChat.App.ViewModels;
using UChat.App.Views;

namespace UChat.Tests;

public class TestAppBuilder
{
    private static readonly object InitLock = new();

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<UChat.App.App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions());

    public static void EnsureInitialized()
    {
        lock (InitLock)
        {
            if (Application.Current is null)
            {
                BuildAvaloniaApp().SetupWithoutStarting();
            }
        }
    }
}

public class AppLaunchTests
{
    [Fact]
    public void App_And_MainWindow_Initialize_Successfully()
    {
        TestAppBuilder.EnsureInitialized();

        var window = new MainWindow
        {
            DataContext = new MainViewModel()
        };

        window.Show();

        Assert.NotNull(Application.Current);
        Assert.True(window.IsVisible);

        window.Close();
    }
}