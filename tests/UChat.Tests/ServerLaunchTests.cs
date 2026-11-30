using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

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
    public async Task Server_Boots_And_Handles_Http_Pipeline()
    {
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/", TestContext.Current.CancellationToken);

        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
    }
}