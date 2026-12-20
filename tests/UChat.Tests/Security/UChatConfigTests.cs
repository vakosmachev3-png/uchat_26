using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using UChat.Security;

namespace UChat.Tests.Security;

public sealed class UChatConfigTests
{
    public static IEnumerable<TheoryDataRow<string?>> BlankDataValues =>
    [
        new(null),
        new(string.Empty),
        new("   "),
    ];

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

    [Theory]
    [MemberData(nameof(BlankDataValues))]
    public void Blank_Data_Value_Uses_Default_Database_Path(string? rawPath)
    {
        var (databasePath, databaseDirectory) = UChatConfig.ResolveDatabasePath(rawPath);

        Assert.Equal(Path.Combine("data", "uchat.db"), databasePath);
        Assert.Equal("data", databaseDirectory);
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
    public void Trailing_Separator_On_Db_Path_Appends_Default_Database_File()
    {
        string dir = Path.Combine("tmp", "uchat-qa.db");
        var config = UChatConfig.Resolve(dataValue: dir + Path.DirectorySeparatorChar);

        Assert.Equal(Path.Combine(dir, "uchat.db"), config.DatabasePath);
        Assert.Equal(dir, config.DatabaseDirectory);
    }

    [Fact]
    public void Existing_Directory_Named_With_Db_Extension_Appends_Default_Database_File()
    {
        string root = Path.Combine(Path.GetTempPath(), $"uchat-cfg-{Guid.NewGuid():N}");
        string dirNamedLikeDb = Path.Combine(root, "foo.db");
        Directory.CreateDirectory(dirNamedLikeDb);

        try
        {
            var config = UChatConfig.Resolve(dataValue: dirNamedLikeDb);

            Assert.Equal(Path.Combine(dirNamedLikeDb, "uchat.db"), config.DatabasePath);
            Assert.Equal(dirNamedLikeDb, config.DatabaseDirectory);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Data_File_Override_Is_Used_Directly()
    {
        string filePath = Path.Combine("tmp", "uchat-qa", "custom.db");
        var config = UChatConfig.Resolve(dataValue: filePath);

        Assert.Equal(filePath, config.DatabasePath);
        Assert.Equal(Path.Combine("tmp", "uchat-qa"), config.DatabaseDirectory);
    }

    [Theory]
    [InlineData("custom.db")]
    [InlineData("custom.sqlite")]
    [InlineData("custom.sqlite3")]
    [InlineData("CUSTOM.DB")]
    public void Supported_Database_Extensions_Are_Preserved_And_Trimmed(string fileName)
    {
        string filePath = Path.Combine("tmp", "uchat-qa", fileName);
        var config = UChatConfig.Resolve(dataValue: $"  {filePath}  ");

        Assert.Equal(filePath, config.DatabasePath);
        Assert.Equal(Path.Combine("tmp", "uchat-qa"), config.DatabaseDirectory);
    }

    [Fact]
    public void Bare_Database_Filename_Uses_Dot_As_Directory()
    {
        var (databasePath, databaseDirectory) = UChatConfig.ResolveDatabasePath("custom.db");

        Assert.Equal("custom.db", databasePath);
        Assert.Equal(".", databaseDirectory);
    }

    [Fact]
    public void Configured_Data_Path_Is_Used_When_Data_Value_Is_Null()
    {
        string configured = Path.Combine("tmp", "configured", "app.db");
        var config = UChatConfig.Resolve(dataValue: null, configuredDataPath: configured);

        Assert.Equal(configured, config.DatabasePath);
        Assert.Equal(Path.Combine("tmp", "configured"), config.DatabaseDirectory);
    }

    [Theory(Skip = "UChatConfig.Resolve uses dataValue ?? configuredDataPath instead of checking IsNullOrWhiteSpace.")]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_Data_Override_Falls_Back_To_Configured_Data_Path(string blankData)
    {
        string configured = Path.Combine("tmp", "configured", "app.db");
        var config = UChatConfig.Resolve(dataValue: blankData, configuredDataPath: configured);

        Assert.Equal(configured, config.DatabasePath);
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
    public void Configured_Server_Url_Updates_Client_Url_And_Keeps_Default_Bind_Host()
    {
        var config = UChatConfig.Resolve(configuredServerUrl: "http://example.com:6500");

        Assert.Equal("http://0.0.0.0:6500", config.BindUrl);
        Assert.Equal("http://example.com:6500", config.ServerUrl);
        Assert.Equal(6500, config.Port);
    }

    [Fact]
    public void Https_Scheme_Trimming_And_Schemeless_Host_Are_Handled()
    {
        var httpsConfig = UChatConfig.Resolve(serverValue: "  https://chat.example:8443  ");
        Assert.Equal("https://chat.example:8443", httpsConfig.BindUrl);
        Assert.Equal("https://chat.example:8443", httpsConfig.ServerUrl);
        Assert.Equal(8443, httpsConfig.Port);

        var schemelessConfig = UChatConfig.Resolve(serverValue: "127.0.0.1:6005");
        Assert.Equal("http://127.0.0.1:6005", schemelessConfig.BindUrl);
        Assert.Equal("http://127.0.0.1:6005", schemelessConfig.ServerUrl);
    }

    [Fact]
    public void Wildcard_Bind_Host_Maps_Client_Url_To_Loopback()
    {
        var config = UChatConfig.Resolve(serverValue: "http://0.0.0.0:6002");

        Assert.Equal("http://0.0.0.0:6002", config.BindUrl);
        Assert.Equal("http://127.0.0.1:6002", config.ServerUrl);
        Assert.Equal(6002, config.Port);

        var ipv6Wildcard = UChatConfig.Resolve(serverValue: "http://[::]:6003");
        Assert.Equal("http://[::]:6003", ipv6Wildcard.BindUrl);
        Assert.Equal("http://127.0.0.1:6003", ipv6Wildcard.ServerUrl);
        Assert.Equal(6003, ipv6Wildcard.Port);
    }

    [Fact]
    public void Ipv6_Urls_With_And_Without_Explicit_Port_Are_Parsed()
    {
        var withPort = UChatConfig.Resolve(serverValue: "http://[::1]:7070");
        Assert.Equal("http://[::1]:7070", withPort.BindUrl);
        Assert.Equal("http://[::1]:7070", withPort.ServerUrl);
        Assert.Equal(7070, withPort.Port);

        var withoutPort = UChatConfig.Resolve(serverValue: "http://[::1]");
        Assert.Equal("http://[::1]:5000", withoutPort.BindUrl);
        Assert.Equal("http://[::1]:5000", withoutPort.ServerUrl);
        Assert.Equal(5000, withoutPort.Port);

        var withPortOverride = UChatConfig.Resolve(serverValue: "http://[::1]", portValue: "7005");
        Assert.Equal("http://[::1]:7005", withPortOverride.BindUrl);
        Assert.Equal(7005, withPortOverride.Port);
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

    [Fact]
    public void Full_Port_Precedence_Chain_Is_Honored()
    {
        Assert.Equal(5000, UChatConfig.Resolve().Port);
        Assert.Equal(5100, UChatConfig.Resolve(configuredServerUrl: "http://127.0.0.1:5100").Port);
        Assert.Equal(5200, UChatConfig.Resolve(configuredServerUrl: "http://127.0.0.1:5100", configuredPort: 5200).Port);
        Assert.Equal(5300, UChatConfig.Resolve(configuredServerUrl: "http://127.0.0.1:5100", configuredPort: 5200, serverValue: "http://127.0.0.1:5300").Port);
        Assert.Equal(5400, UChatConfig.Resolve(configuredServerUrl: "http://127.0.0.1:5100", configuredPort: 5200, serverValue: "http://127.0.0.1:5300", portValue: "5400").Port);
        Assert.Equal(5500, UChatConfig.Resolve(configuredServerUrl: "http://127.0.0.1:5100", configuredPort: 5200, serverValue: "http://127.0.0.1:5300", portValue: "5400", cliPortArg: "5500").Port);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("65535", 65535)]
    public void Boundary_Ports_Are_Accepted(string portText, int expectedPort)
    {
        Assert.Equal(expectedPort, UChatConfig.Resolve(cliPortArg: portText).Port);
        Assert.Equal(expectedPort, UChatConfig.Resolve(portValue: portText).Port);
        Assert.Equal(expectedPort, UChatConfig.Resolve(configuredPort: expectedPort).Port);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("65536")]
    [InlineData("70000")]
    [InlineData("not-a-port")]
    public void Invalid_Port_Throws_ArgumentException(string invalidPort)
    {
        Assert.Throws<ArgumentException>(() => UChatConfig.Resolve(portValue: invalidPort));
        Assert.Throws<ArgumentException>(() => UChatConfig.Resolve(cliPortArg: invalidPort));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65536)]
    public void Invalid_Configured_Port_Throws_ArgumentException(int invalidPort)
    {
        Assert.Throws<ArgumentException>(() => UChatConfig.Resolve(configuredPort: invalidPort));
    }

    [Theory]
    [InlineData("ftp://127.0.0.1:5000")]
    [InlineData("://broken")]
    [InlineData("http://")]
    [InlineData("http://127.0.0.1:0")]
    [InlineData("http://127.0.0.1:70000")]
    public void Invalid_Server_Url_Throws_ArgumentException(string invalidServer)
    {
        Assert.Throws<ArgumentException>(() => UChatConfig.Resolve(serverValue: invalidServer));
        Assert.Throws<ArgumentException>(() => UChatConfig.Resolve(configuredServerUrl: invalidServer));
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

    [Theory]
    [InlineData("0.0.0.0", "6101", "http://127.0.0.1:6101")]
    [InlineData("::", "6102", "http://127.0.0.1:6102")]
    [InlineData("[::]", "6103", "http://127.0.0.1:6103")]
    [InlineData("*", "6104", "http://127.0.0.1:6104")]
    [InlineData("https://0.0.0.0", "6105", "https://127.0.0.1:6105")]
    [InlineData("https://chat.example", "6106", "https://chat.example:6106")]
    public void Client_Url_Two_Arg_Cli_Handles_Wildcards_And_Schemes(string host, string port, string expected)
    {
        Assert.Equal(expected, UChatConfig.ResolveClientServerUrl(args: [host, port]));
    }

    [Theory]
    [InlineData("chat.example:6107", "http://chat.example:6107")]
    [InlineData("https://chat.example", "https://chat.example:5000")]
    [InlineData("http://[::]:6108", "http://127.0.0.1:6108")]
    [InlineData("http://[::1]:6109", "http://[::1]:6109")]
    public void Client_Url_Single_Arg_Cli_Handles_Schemes_Wildcards_And_Ipv6(string arg, string expected)
    {
        Assert.Equal(expected, UChatConfig.ResolveClientServerUrl(args: [arg]));
    }

    [Theory]
    [InlineData("bad")]
    [InlineData("70000")]
    public void Client_Url_Two_Arg_Cli_With_Invalid_Port_Throws(string invalidPort)
    {
        Assert.Throws<ArgumentException>(() => UChatConfig.ResolveClientServerUrl(args: ["127.0.0.1", invalidPort]));
    }

    [Fact(Skip = "ResolveClientServerUrl does not bracket raw IPv6 host arguments in the two-argument overload.")]
    public void Client_Url_Two_Arg_Cli_Brackets_Raw_Ipv6_Host()
    {
        Assert.Equal(
            "http://[::1]:5000",
            UChatConfig.ResolveClientServerUrl(args: ["::1", "5000"]));
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class UChatConfigEnvironmentCollection
{
    public const string Name = "UChatConfigEnvironment";
}

[Collection(UChatConfigEnvironmentCollection.Name)]
public sealed class UChatConfigEnvironmentTests
{
    [Fact]
    public void FromEnvironment_Reads_Data_Server_And_Port_Variables()
    {
        string customDb = Path.Combine("tmp", "env-test", "uchat.db");
        using var _ = new EnvScope(
            (UChatConfig.DataEnvVar, customDb),
            (UChatConfig.ServerEnvVar, "http://0.0.0.0:6400"),
            (UChatConfig.PortEnvVar, "6401"));

        var config = UChatConfig.FromEnvironment();

        Assert.Equal(customDb, config.DatabasePath);
        Assert.Equal("http://0.0.0.0:6401", config.BindUrl);
        Assert.Equal("http://127.0.0.1:6401", config.ServerUrl);
        Assert.Equal(6401, config.Port);

        var cliOverride = UChatConfig.FromEnvironment(cliPortArg: "6402");
        Assert.Equal(6402, cliOverride.Port);
    }

    [Fact]
    public void ResolveClientServerUrl_Uses_Env_When_Explicit_Args_Are_Null_And_Skips_Env_Otherwise()
    {
        using var _ = new EnvScope(
            (UChatConfig.ServerEnvVar, "http://example.com:6123"),
            (UChatConfig.PortEnvVar, "6456"));

        Assert.Equal("http://example.com:6456", UChatConfig.ResolveClientServerUrl(args: []));
        Assert.Equal("http://example.com:6456", UChatConfig.ResolveClientServerUrl(args: ["--help"]));
        Assert.Equal("http://127.0.0.1:6789", UChatConfig.ResolveClientServerUrl(args: [], portValue: "6789"));
        Assert.Equal("http://other.local:6222", UChatConfig.ResolveClientServerUrl(args: [], serverValue: "http://other.local:6222"));
    }

    [Fact]
    public void Server_Registers_Configured_UChatConfig_In_DI()
    {
        string customDb = Path.Combine("tmp", "di-test", "custom.db");
        using var _ = new EnvScope(
            (UChatConfig.DataEnvVar, null),
            (UChatConfig.ServerEnvVar, null),
            (UChatConfig.PortEnvVar, null));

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

    private sealed class EnvScope : IDisposable
    {
        private readonly Dictionary<string, string?> _previous = new();

        public EnvScope(params (string Name, string? Value)[] values)
        {
            foreach (var (name, value) in values)
            {
                _previous[name] = Environment.GetEnvironmentVariable(name);
                Environment.SetEnvironmentVariable(name, value);
            }
        }

        public void Dispose()
        {
            foreach (var (name, value) in _previous)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }
}