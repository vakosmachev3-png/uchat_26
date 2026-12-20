using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using UChat.App.ViewModels;
using UChat.Protocol.Client;
using UChat.Protocol.SignalR;

namespace UChat.App;

public sealed class App : Application
{
    private const string ServerEnvVar = "UCHAT_SERVER";
    private const string ConfigFileName = "uchat.config.json";

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var serverUri = ResolveServerUri(desktop.Args);
            var services = new ServiceCollection();
            services.AddSingleton(new HttpClient { BaseAddress = serverUri });
            services.AddSingleton<ApiClient>();
            services.AddSingleton(provider => new SignalRClient(
                serverUri,
                provider.GetRequiredService<ApiClient>()));
            var serviceProvider = services.BuildServiceProvider();

            var apiClient = serviceProvider.GetRequiredService<ApiClient>();
            var signalRClient = serviceProvider.GetRequiredService<SignalRClient>();
            var viewModel = new MainWindowViewModel(apiClient, signalRClient);

            desktop.MainWindow = new MainWindow(
                viewModel,
                serverUri.ToString(),
                disposeAsync: () => serviceProvider.DisposeAsync().AsTask());
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static Uri ResolveServerUri(string[]? args)
    {
        if (args is { Length: > 0 })
        {
            if (args.Length != 2 || !int.TryParse(args[1], out var port) || port is < 1 or > 65535)
                throw new ArgumentException("Usage: uchat <server-ip> <port>");

            return new UriBuilder(Uri.UriSchemeHttp, args[0], port).Uri;
        }

        var raw = Environment.GetEnvironmentVariable(ServerEnvVar);

        if (string.IsNullOrWhiteSpace(raw))
            raw = TryReadServerFromFile(ConfigFileName);

        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidOperationException(
                $"Server address is not set in '{ServerEnvVar}' or '{ConfigFileName}'.");

        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri))
            throw new InvalidOperationException($"Invalid server URI: '{raw}'.");

        return uri;
    }

    private static string? TryReadServerFromFile(string fileName)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, fileName),
            Path.Combine(Directory.GetCurrentDirectory(), fileName)
        };

        foreach (var path in candidates)
        {
            if (!File.Exists(path))
                continue;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("UCHAT_SERVER", out var prop) ||
                    doc.RootElement.TryGetProperty("UChat_Server", out prop) ||
                    doc.RootElement.TryGetProperty("Server", out prop))
                {
                    return prop.GetString();
                }
            }
            catch
            {
                // Ignore errors and try the next candidate
            }
        }

        return null;
    }
}
