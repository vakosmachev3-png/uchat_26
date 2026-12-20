using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using UChat.Security;

namespace UChat.Tests.Security;

public sealed class UChatConfigTests
{
    [Fact]
    public void Defaults_Are_Applied_When_No_Overrides_Provided()
    {
        var config = UChatConfig.Resolve();

        Assert.Equal(Path.Combine("data", "uchat.db"), config.DatabasePath);
        Assert.Equal("data", config.DatabaseDirectory);
        Assert.Equal("http://127.0.0.1:5000", config.ServerUrl);
        Assert.Equal("http://0.0.0.0:5000", config.BindUrl);
        Assert.Equal(5000, config.Port);
        Assert.Equal($"Data Source={Path.Combine("data", "uchat.db")}", config.GetSqliteConnectionString());
    }

    [Fact]
    public void Data_Directory_Override_Appends_Default_Database_File()
    {
        string dir = Path.Combine("tmp", "uchat-qa");
        var config = UChatConfig.Resolve(dataValue: dir);

        Assert.Equal(Path.Combine(dir, "uchat.db"), config.DatabasePath);
        Assert.Equal(dir, config.DatabaseDirectory);
    }

    [Fact]
    public void Data_File_Override_Is_Used_Directly()
    {
        string filePath = Path.Combine("tmp", "uchat-qa", "custom.db");
        var config = UChatConfig.Resolve(dataValue: filePath);

        Assert.Equal(filePath, config.DatabasePath);
        Assert.Equal(Path.Combine("tmp", "uchat-qa"), config.DatabaseDirectory);
    }

    [Fact]
    public void Server_Url_Override_Sets_Bind_Address_And_Port()
    {
        var config = UChatConfig.Resolve(serverValue: "http://127.0.0.1:6001");

        Assert.Equal("http://127.0.0.1:6001", config.BindUrl);
        Assert.Equal("http://127.0.0.1:6001", config.ServerUrl);
        Assert.Equal(6001, config.Port);
    }

    [Fact]
    public void Server_Url_Without_Port_Uses_Default_Port()
    {
        var config = UChatConfig.Resolve(serverValue: "http://127.0.0.1");

        Assert.Equal("http://127.0.0.1:5000", config.BindUrl);
        Assert.Equal("http://127.0.0.1:5000", config.ServerUrl);
        Assert.Equal(5000, config.Port);
    }

    [Fact]
    public void Wildcard_Bind_Host_Maps_Client_Url_To_Loopback()
    {
        var config = UChatConfig.Resolve(serverValue: "http://0.0.0.0:6002");

        Assert.Equal("http://0.0.0.0:6002", config.BindUrl);
        Assert.Equal("http://127.0.0.1:6002", config.ServerUrl);
        Assert.Equal(6002, config.Port);
    }

    [Fact]
    public void Explicit_Port_Overrides_Port_From_Server_Url()
    {
        var config = UChatConfig.Resolve(
            serverValue: "http://127.0.0.1:6001",
            portValue: "7005");

        Assert.Equal("http://127.0.0.1:7005", config.BindUrl);
        Assert.Equal("http://127.0.0.1:7005", config.ServerUrl);
        Assert.Equal(7005, config.Port);
    }

    [Fact]
    public void Cli_Port_Overrides_Environment_Port()
    {
        var config = UChatConfig.Resolve(
            serverValue: "http://127.0.0.1:6001",
            portValue: "7005",
            cliPortArg: "8080");

        Assert.Equal("http://127.0.0.1:8080", config.BindUrl);
        Assert.Equal(8080, config.Port);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("70000")]
    [InlineData("not-a-port")]
    public void Invalid_Port_Throws_ArgumentException(string invalidPort)
    {
        Assert.Throws<ArgumentException>(() => UChatConfig.Resolve(portValue: invalidPort));
    }

    [Theory]
    [InlineData("ftp://127.0.0.1:5000")]
    [InlineData("://broken")]
    public void Invalid_Server_Url_Throws_ArgumentException(string invalidServer)
    {
        Assert.Throws<ArgumentException>(() => UChatConfig.Resolve(serverValue: invalidServer));
    }

    [Fact]
    public void Client_Url_Resolution_Supports_Cli_Args_And_Env_Fallback()
    {
        Assert.Equal(
            "http://127.0.0.1:6100",
            UChatConfig.ResolveClientServerUrl(args: ["127.0.0.1", "6100"]));

        Assert.Equal(
            "http://127.0.0.1:6200",
            UChatConfig.ResolveClientServerUrl(args: [], serverValue: "http://127.0.0.1:6200"));

        Assert.Equal(
            "http://127.0.0.1:6300",
            UChatConfig.ResolveClientServerUrl(args: [], portValue: "6300"));
    }

    [Fact]
    public void Server_Registers_Configured_UChatConfig_In_DI()
    {
        string customDb = Path.Combine("tmp", "di-test", "custom.db");

        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("UChat:DataPath", customDb);
                builder.UseSetting("UChat:Port", "5000");
            });

        var config = factory.Services.GetRequiredService<UChatConfig>();

        Assert.Equal(customDb, config.DatabasePath);
        Assert.InRange(config.Port, 1, 65535);
    }
}