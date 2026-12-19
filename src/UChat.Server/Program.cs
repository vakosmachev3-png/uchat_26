using UChat.Security;
using UChat.Server.Extensions;
using UChat.Server.Routing;

var builder = WebApplication.CreateBuilder(args);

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

builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateOnBuild = true;
    options.ValidateScopes = true;
});

builder.Services.AddSingleton(config);
builder.Services.AddUChatServer();

var app = builder.Build();

app.Urls.Clear();
app.Urls.Add(config.BindUrl);

Console.WriteLine($"uchat_server started (PID: {Environment.ProcessId}) on {config.BindUrl} (port {config.Port})");
Console.WriteLine($"uchat_server data path: {config.DatabasePath}");

app.MapHealthChecks(Endpoints.Health);
app.MapControllers();

app.Run();

return 0;

public partial class Program { }