using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using UChat.Data;
using UChat.Security;
using UChat.Server.Auth;
using UChat.Server.Realtime;
using UChat.Server.Routing;
using UChat.Server.Storage;

namespace UChat.Tests.Server;

[CollectionDefinition("Server", DisableParallelization = true)]
public sealed class ServerCollection;

public class UChatServerFactory : WebApplicationFactory<Program>
{
    private readonly string _dataDir =
        Path.Combine(Path.GetTempPath(), $"uchat_test_{Guid.NewGuid():N}");
    private readonly string? _previousPort;
    private readonly string? _previousData;

    public string DataDirectory => _dataDir;

    public UChatServerFactory()
    {
        _previousPort = Environment.GetEnvironmentVariable("UCHAT_PORT");
        _previousData = Environment.GetEnvironmentVariable("UCHAT_DATA");

        Directory.CreateDirectory(_dataDir);

        if (string.IsNullOrWhiteSpace(_previousPort))
        {
            Environment.SetEnvironmentVariable("UCHAT_PORT", "5000");
        }

        Environment.SetEnvironmentVariable("UCHAT_DATA", _dataDir);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();

        Environment.SetEnvironmentVariable("UCHAT_PORT", _previousPort);
        Environment.SetEnvironmentVariable("UCHAT_DATA", _previousData);

        if (Directory.Exists(_dataDir))
        {
            Directory.Delete(_dataDir, recursive: true);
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
        var contacts = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var rooms = scope.ServiceProvider.GetRequiredService<IRoomRepository>();

        Assert.NotNull(users);
        Assert.Same(users, messages);
        Assert.Same(users, contacts);
        Assert.Same(users, rooms);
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
        Assert.Same(
            scope1.ServiceProvider.GetRequiredService<IFileValidator>(),
            scope2.ServiceProvider.GetRequiredService<IFileValidator>());
        Assert.Same(
            scope1.ServiceProvider.GetRequiredService<IContactIdentifierValidator>(),
            scope2.ServiceProvider.GetRequiredService<IContactIdentifierValidator>());
        Assert.Same(
            scope1.ServiceProvider.GetRequiredService<IRoomAccessPolicy>(),
            scope2.ServiceProvider.GetRequiredService<IRoomAccessPolicy>());
        Assert.Same(
            scope1.ServiceProvider.GetRequiredService<ISqlLikeEscaper>(),
            scope2.ServiceProvider.GetRequiredService<ISqlLikeEscaper>());
        Assert.Same(
            scope1.ServiceProvider.GetRequiredService<IFileStorageService>(),
            scope2.ServiceProvider.GetRequiredService<IFileStorageService>());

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
