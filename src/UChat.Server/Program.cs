using System.Reflection;
using Microsoft.Extensions.Hosting;
using UChat.Data;
using UChat.Protocol.Routing;
using UChat.Security;
using UChat.Server;
using UChat.Server.Auth;
using UChat.Server.Extensions;
using UChat.Server.Realtime;
using UChat.Server.Routing;

var parsed = DaemonLauncher.ParseArgs(args);

var builder = WebApplication.CreateBuilder(parsed.AppArgs);

var cliPortArg = parsed.AppArgs is [var arg] && !arg.StartsWith('-') ? arg : null;
var uchatSection = builder.Configuration.GetSection("UChat");

bool hasExplicitPortSource = cliPortArg is not null
    || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(UChatConfig.PortEnvVar))
    || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(UChatConfig.ServerEnvVar))
    || !string.IsNullOrWhiteSpace(uchatSection["Port"])
    || !string.IsNullOrWhiteSpace(uchatSection["ServerUrl"]);

if (!hasExplicitPortSource)
{
    Console.Error.WriteLine("Usage: uchat_server <port>");
    return 1;
}

UChatConfig config;
try
{
    config = UChatConfig.FromEnvironment(
        cliPortArg: cliPortArg,
        configuredDataPath: uchatSection["DataPath"],
        configuredServerUrl: uchatSection["ServerUrl"],
        configuredPort: uchatSection.GetValue<int?>("Port"));
}
catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine("Usage: uchat_server <port>");
    return 1;
}

bool isDirectLaunch = Assembly.GetEntryAssembly() == typeof(Program).Assembly;

if (isDirectLaunch && !parsed.IsWorker && !parsed.IsForeground)
{
    return DaemonLauncher.StartDetached(parsed.AppArgs, null, timeoutSeconds: 15);
}

if (isDirectLaunch && parsed.IsWorker)
{
    DaemonLauncher.DetachWorkerSession(null);
}

builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateOnBuild = true;
    options.ValidateScopes = true;
});

builder.Services.AddSingleton(config);
builder.Services.AddUChatServer();

WebApplication app;
try
{
    app = builder.Build();

    await app.Services.GetRequiredService<SqliteChatRepository>().InitializeAsync();

    app.Urls.Clear();
    app.Urls.Add(config.BindUrl);

    app.UseMiddleware<SessionAuthMiddleware>();

    app.MapHealthChecks(Endpoints.Health);
    app.MapControllers();
    app.MapHub<ChatHub>(ApiRoutes.ChatHub);

    await app.StartAsync();

    var startupMessage = $"uchat_server started (PID: {Environment.ProcessId}) on {config.BindUrl} (port {config.Port})";
    Console.WriteLine(startupMessage);
    Console.WriteLine($"uchat_server data path: {config.DatabasePath}");

    if (isDirectLaunch && parsed.IsWorker)
    {
        DaemonLauncher.NotifyReady(parsed.ReadyFile, Environment.ProcessId, startupMessage);
    }
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    if (isDirectLaunch && parsed.IsWorker)
    {
        DaemonLauncher.NotifyFailed(parsed.ReadyFile, ex.Message);
    }

    Console.Error.WriteLine($"uchat_server failed to start: {ex.Message}");
    return 1;
}

await app.WaitForShutdownAsync();

return 0;

public partial class Program { }