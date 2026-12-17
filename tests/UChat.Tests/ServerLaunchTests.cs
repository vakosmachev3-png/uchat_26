using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

using UChat.Server.Routing;

namespace UChat.Tests;

public class UChatServerFactory : WebApplicationFactory<Program>
{
    public UChatServerFactory()
    {
        Environment.SetEnvironmentVariable("UCHAT_PORT", "5000");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Environment.SetEnvironmentVariable("UCHAT_PORT", null);
        }

        base.Dispose(disposing);
    }
}

public class ServerLaunchTests(UChatServerFactory factory) : IClassFixture<UChatServerFactory>
{
    [Fact]
    public async Task Health_Endpoint_Returns_Healthy()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();

        var response = await client.GetAsync(Endpoints.Health, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", body);
    }
}