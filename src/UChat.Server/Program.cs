using UChat.Protocol.Routing;
using UChat.Server;
using UChat.Server.Auth;
using UChat.Server.Extensions;
using UChat.Server.Realtime;
<<<<<<< HEAD
using UChat.Data;
=======
using UChat.Server.Routing;
using System.Reflection;
using Microsoft.Extensions.Hosting;

var daemon = DaemonLauncher.ParseArgs(args);
>>>>>>> 1c78007 (feat(server)+test(server): daemonize server startup and add CLI tests and daemon startup tests)

var portArg = Environment.GetEnvironmentVariable("UCHAT_PORT")
    ?? (daemon.AppArgs is [var arg] ? arg : null);

if (!int.TryParse(portArg, out int port) || port is < 1 or > 65535)
{
    Console.Error.WriteLine("Usage: uchat_server <port>");
    return 1;
}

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
    app.Urls.Add($"http://0.0.0.0:{port}");
>>>>>>> 1c78007 (feat(server)+test(server): daemonize server startup and add CLI tests and daemon startup tests)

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