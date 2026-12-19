using UChat.Server.Auth;
using UChat.Server.Extensions;
using UChat.Server.Routing;
using UChat.Protocol.Routing;
using UChat.Server.Realtime;
using UChat.Data;

var portArg = Environment.GetEnvironmentVariable("UCHAT_PORT")
    ?? (args is [var arg] ? arg : null);

if (!int.TryParse(portArg, out int port) || port is < 1 or > 65535)
{
    Console.Error.WriteLine("Usage: uchat_server <port>");
    return 1;
}

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateOnBuild = true;
    options.ValidateScopes = true;
});

builder.Services.AddUChatServer();

var app = builder.Build();

await app.Services.GetRequiredService<SqliteChatRepository>().InitializeAsync();

app.Urls.Clear();
app.Urls.Add($"http://0.0.0.0:{port}");

Console.WriteLine($"uchat_server started (PID: {Environment.ProcessId}) on port {port}");

app.UseMiddleware<SessionAuthMiddleware>();

app.MapHealthChecks(Endpoints.Health);
app.MapControllers();
app.MapHub<ChatHub>(ApiRoutes.ChatHub);

app.Run();

return 0;

public partial class Program { }