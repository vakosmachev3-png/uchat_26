using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using UChat.Protocol.Client;

namespace UChat.Tests.Data;

internal sealed class E2eServer : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("UChat:Port", "5000");

    public ApiClient CreateApiClient() => new(CreateClient());
}
