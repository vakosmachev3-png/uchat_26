<<<<<<< HEAD
using UChat.Protocol.Routing;
using UChat.Server;
using UChat.Server.Auth;
=======
using UChat.Security;
>>>>>>> a02b52b (feat: add environment configuration support (#27))
using UChat.Server.Extensions;
using UChat.Server.Realtime;
using UChat.Data;
using UChat.Server.Routing;
using System.Reflection;
using Microsoft.Extensions.Hosting;

var daemon = DaemonLauncher.ParseArgs(args);

<<<<<<< HEAD
var portArg = Environment.GetEnvironmentVariable("UCHAT_PORT")
    ?? (daemon.AppArgs is [var arg] ? arg : null);
=======
var builder = WebApplication.CreateBuilder(args);
>>>>>>> a02b52b (feat: add environment configuration support (#27))

var cliPortArg = args is [var arg] && !arg.StartsWith('-') ? arg : null;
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

<<<<<<< HEAD
bool isDirectLaunch = Assembly.GetEntryAssembly() == typeof(Program).Assembly;

if (isDirectLaunch && !daemon.IsWorker && !daemon.IsForeground)
{
    return DaemonLauncher.StartDetached(daemon.AppArgs);
}

var builder = WebApplication.CreateBuilder(daemon.AppArgs);

builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateOnBuild = true;
    options.ValidateScopes = true;
});
=======
UChatConfig config;
try
{
    config = UChatConfig.FromEnvironment(
        cliPortArg: cliPortArg,
        configuredDataPath: uchatSection["DataPath"],
        configuredServerUrl: uchatSection["ServerUrl"],
        configuredPort: uchatSection.GetValue<int?>("Port"));
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine("Usage: uchat_server <port>");
    return 1;
}
>>>>>>> a02b52b (feat: add environment configuration support (#27))

builder.Services.AddSingleton(config);
builder.Services.AddUChatServer();

WebApplication app;
try
{
    app = builder.Build();

<<<<<<< HEAD
    await app.Services.GetRequiredService<SqliteChatRepository>().InitializeAsync();

    app.Urls.Clear();
    app.Urls.Add($"http://0.0.0.0:{port}");
=======
app.Urls.Clear();
app.Urls.Add(config.BindUrl);

Console.WriteLine($"uchat_server started (PID: {Environment.ProcessId}) on {config.BindUrl} (port {config.Port})");
Console.WriteLine($"uchat_server data path: {config.DatabasePath}");
>>>>>>> a02b52b (feat: add environment configuration support (#27))

    app.UseMiddleware<SessionAuthMiddleware>();

    app.MapHealthChecks(Endpoints.Health);
    app.MapControllers();
    app.MapHub<ChatHub>(ApiRoutes.ChatHub);

    await app.StartAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Console.Error.WriteLine($"Failed to start uchat_server: {ex.Message}");
    if (daemon.IsWorker)
    {
        DaemonLauncher.NotifyFailed(daemon.ReadyFile, ex.Message);
    }
    return 1;
}

string startupMessage = $"uchat_server started (PID: {Environment.ProcessId}) on port {port}";
Console.WriteLine(startupMessage);

if (daemon.IsWorker)
{
    DaemonLauncher.NotifyReady(daemon.ReadyFile, Environment.ProcessId, startupMessage);
}

await app.WaitForShutdownAsync();
return 0;

public partial class Program { }