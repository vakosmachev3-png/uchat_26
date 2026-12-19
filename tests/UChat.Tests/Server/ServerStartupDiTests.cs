using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using UChat.Data;
using UChat.Security;
using UChat.Server.Auth;
using UChat.Server.Realtime;
using UChat.Server.Routing;

namespace UChat.Tests.Server;

[CollectionDefinition("Server", DisableParallelization = true)]
public sealed class ServerCollection;

public class UChatServerFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"uchat_test_{Guid.NewGuid():N}.db");
    private readonly string? _previousPort;
    private readonly string? _previousData;

    public UChatServerFactory()
    {
        _previousPort = Environment.GetEnvironmentVariable("UCHAT_PORT");
        _previousData = Environment.GetEnvironmentVariable("UCHAT_DATA");

        if (string.IsNullOrWhiteSpace(_previousPort))
        {
            Environment.SetEnvironmentVariable("UCHAT_PORT", "5000");
        }

        Environment.SetEnvironmentVariable("UCHAT_DATA", _dbPath);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();

        Environment.SetEnvironmentVariable("UCHAT_PORT", _previousPort);
        Environment.SetEnvironmentVariable("UCHAT_DATA", _previousData);

        foreach (var path in (string[])[_dbPath, $"{_dbPath}-wal", $"{_dbPath}-shm"])
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}

[Collection("Server")]
public class ServerLaunchTests(UChatServerFactory factory) : IClassFixture<UChatServerFactory>
{
    [Fact]
    public async Task Health_Endpoint_Returns_OK()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();

        var response = await client.GetAsync(Endpoints.Health, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", body);
    }

    [Fact]
    public void ServiceProvider_Resolves_Repositories_As_Shared_Instance()
    {
        using var scope = factory.Services.CreateScope();

        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var messages = scope.ServiceProvider.GetRequiredService<IMessageRepository>();

        Assert.NotNull(users);
        Assert.Same(users, messages);
    }

    [Fact]
    public void ServiceProvider_Resolves_Security_And_Notifier_As_Singletons_And_CurrentUser_As_Scoped()
    {
        using var scope1 = factory.Services.CreateScope();
        using var scope2 = factory.Services.CreateScope();

        Assert.Same(
            scope1.ServiceProvider.GetRequiredService<IPasswordHasher>(),
            scope2.ServiceProvider.GetRequiredService<IPasswordHasher>());
        Assert.Same(
            scope1.ServiceProvider.GetRequiredService<ISessionService>(),
            scope2.ServiceProvider.GetRequiredService<ISessionService>());

        var notifier1 = scope1.ServiceProvider.GetRequiredService<IMessageNotifier>();
        var notifier2 = scope2.ServiceProvider.GetRequiredService<IMessageNotifier>();
        Assert.IsType<SignalRMessageNotifier>(notifier1);
        Assert.Same(notifier1, notifier2);

        var ctx1 = scope1.ServiceProvider.GetRequiredService<CurrentUserContext>();
        var user1 = scope1.ServiceProvider.GetRequiredService<ICurrentUser>();
        var user2 = scope2.ServiceProvider.GetRequiredService<ICurrentUser>();

        Assert.Same(ctx1, user1);
        Assert.NotSame(user1, user2);
    }
}