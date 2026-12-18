using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using UChat.Data;
using UChat.Server.Routing;

namespace UChat.Tests.Server;

public class UChatServerFactory : WebApplicationFactory<Program>
{
    static UChatServerFactory()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("UCHAT_PORT")))
        {
            Environment.SetEnvironmentVariable("UCHAT_PORT", "5000");
        }
    }
}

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
}