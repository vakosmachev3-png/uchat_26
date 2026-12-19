namespace UChat.Security;

public sealed record UChatConfig(
    string DatabasePath,
    string DatabaseDirectory,
    string ServerUrl,
    string BindUrl,
    int Port)
{
    public const string DataEnvVar = "UCHAT_DATA";
    public const string ServerEnvVar = "UCHAT_SERVER";
    public const string PortEnvVar = "UCHAT_PORT";

    public const string DefaultDatabaseFileName = "uchat.db";
    public const string DefaultDataDirectory = "data";
    public const string DefaultClientHost = "127.0.0.1";
    public const string DefaultBindHost = "0.0.0.0";
    public const int DefaultPort = 5000;
    public const string DefaultServerUrl = "http://127.0.0.1:5000";

    private static readonly string[] DatabaseFileExtensions = [".db", ".sqlite", ".sqlite3"];

    public string GetSqliteConnectionString() => $"Data Source={DatabasePath}";

    public static UChatConfig FromEnvironment(
        string? cliPortArg = null,
        string? configuredDataPath = null,
        string? configuredServerUrl = null,
        int? configuredPort = null)
    {
        return Resolve(
            dataValue: Environment.GetEnvironmentVariable(DataEnvVar),
            serverValue: Environment.GetEnvironmentVariable(ServerEnvVar),
            portValue: Environment.GetEnvironmentVariable(PortEnvVar),
            cliPortArg: cliPortArg,
            configuredDataPath: configuredDataPath,
            configuredServerUrl: configuredServerUrl,
            configuredPort: configuredPort);
    }

    public static UChatConfig Resolve(
        string? dataValue = null,
        string? serverValue = null,
        string? portValue = null,
        string? cliPortArg = null,
        string? configuredDataPath = null,
        string? configuredServerUrl = null,
        int? configuredPort = null)
    {
        (string databasePath, string databaseDirectory) = ResolveDatabasePath(dataValue ?? configuredDataPath);

        Uri? envServerUri = null;
        int? envServerPort = null;
        if (!string.IsNullOrWhiteSpace(serverValue))
        {
            (envServerUri, bool hasExplicitPort) = ParseServerUri(serverValue, ServerEnvVar);
            if (hasExplicitPort)
            {
                envServerPort = envServerUri.Port;
            }
        }

        Uri? configuredUri = null;
        int? configuredServerPort = null;
        if (!string.IsNullOrWhiteSpace(configuredServerUrl))
        {
            (configuredUri, bool hasExplicitPort) = ParseServerUri(configuredServerUrl, "UChat:ServerUrl");
            if (hasExplicitPort)
            {
                configuredServerPort = configuredUri.Port;
            }
        }

        Uri? parsedServerUri = envServerUri ?? configuredUri;

        int? explicitCliPort = ParseOptionalPort(cliPortArg, "CLI port argument");
        int? explicitEnvPort = ParseOptionalPort(portValue, PortEnvVar);

        if (configuredPort is < 1 or > 65535)
        {
            throw new ArgumentException($"Configured port must be between 1 and 65535 (got {configuredPort}).");
        }

        int port = explicitCliPort
            ?? explicitEnvPort
            ?? envServerPort
            ?? configuredPort
            ?? configuredServerPort
            ?? DefaultPort;

        string scheme = parsedServerUri?.Scheme ?? Uri.UriSchemeHttp;

        string bindHost = envServerUri is not null
            ? envServerUri.Host
            : DefaultBindHost;

        string clientHost = parsedServerUri is not null && !IsWildcardHost(parsedServerUri.Host)
            ? parsedServerUri.Host
            : DefaultClientHost;

        string bindUrl = $"{scheme}://{bindHost}:{port}";
        string serverUrl = $"{scheme}://{clientHost}:{port}";

        return new UChatConfig(
            DatabasePath: databasePath,
            DatabaseDirectory: databaseDirectory,
            ServerUrl: serverUrl,
            BindUrl: bindUrl,
            Port: port);
    }

    public static string ResolveClientServerUrl(
        string[]? args = null,
        string? serverValue = null,
        string? portValue = null)
    {
        if (args is [var hostArg, var portArg]
            && !string.IsNullOrWhiteSpace(hostArg)
            && !hostArg.StartsWith('-'))
        {
            int port = ParsePort(portArg, "CLI port argument");
            string cleanHost = hostArg.Trim();

            if (cleanHost.Contains("://", StringComparison.Ordinal))
            {
                (Uri uri, _) = ParseServerUri(cleanHost, "CLI host argument");
                string host = IsWildcardHost(uri.Host) ? DefaultClientHost : uri.Host;
                return $"{uri.Scheme}://{host}:{port}";
            }

            string normalizedHost = IsWildcardHost(cleanHost) ? DefaultClientHost : cleanHost;
            return $"http://{normalizedHost}:{port}";
        }

        if (args is [var singleArg]
            && !string.IsNullOrWhiteSpace(singleArg)
            && !singleArg.StartsWith('-'))
        {
            (Uri uri, bool hasExplicitPort) = ParseServerUri(singleArg, "CLI server argument");
            string host = IsWildcardHost(uri.Host) ? DefaultClientHost : uri.Host;
            int port = hasExplicitPort ? uri.Port : DefaultPort;
            return $"{uri.Scheme}://{host}:{port}";
        }
        bool hasExplicitValues = serverValue is not null || portValue is not null;

        return Resolve(
            serverValue: hasExplicitValues ? serverValue : Environment.GetEnvironmentVariable(ServerEnvVar),
            portValue: hasExplicitValues ? portValue : Environment.GetEnvironmentVariable(PortEnvVar)).ServerUrl;
    }

    public static (string DatabasePath, string DatabaseDirectory) ResolveDatabasePath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            string defaultPath = Path.Combine(DefaultDataDirectory, DefaultDatabaseFileName);
            return (defaultPath, DefaultDataDirectory);
        }

        string trimmed = rawPath.Trim();
        bool endsWithSeparator = trimmed.EndsWith(Path.DirectorySeparatorChar)
            || trimmed.EndsWith(Path.AltDirectorySeparatorChar);

        bool looksLikeDatabaseFile = !endsWithSeparator
            && !Directory.Exists(trimmed)
            && HasDatabaseFileExtension(trimmed);

        string databasePath = looksLikeDatabaseFile
            ? trimmed
            : Path.Combine(trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), DefaultDatabaseFileName);

        string? directory = Path.GetDirectoryName(databasePath);
        string databaseDirectory = string.IsNullOrEmpty(directory) ? "." : directory;

        return (databasePath, databaseDirectory);
    }

    private static bool HasDatabaseFileExtension(string path)
    {
        string extension = Path.GetExtension(path);
        return DatabaseFileExtensions.Any(ext => string.Equals(extension, ext, StringComparison.OrdinalIgnoreCase));
    }

    private static int? ParseOptionalPort(string? rawPort, string sourceName)
    {
        return string.IsNullOrWhiteSpace(rawPort) ? null : ParsePort(rawPort, sourceName);
    }

    private static int ParsePort(string rawPort, string sourceName)
    {
        if (!int.TryParse(rawPort.Trim(), out int port) || port is < 1 or > 65535)
        {
            throw new ArgumentException($"Invalid {sourceName} '{rawPort}'. Port must be an integer between 1 and 65535.");
        }

        return port;
    }

    private static (Uri Uri, bool HasExplicitPort) ParseServerUri(string rawServer, string sourceName)
    {
        string trimmed = rawServer.Trim();
        string normalized = trimmed.Contains("://", StringComparison.Ordinal)
            ? trimmed
            : $"http://{trimmed}";

        if (!Uri.TryCreate(normalized, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host)
            || uri.Port is < 1 or > 65535)
        {
            throw new ArgumentException($"Invalid {sourceName} '{rawServer}'. Expected an http:// or https:// URL with a valid host and port.");
        }

        int schemeEnd = normalized.IndexOf("://", StringComparison.Ordinal) + 3;
        int pathStart = normalized.IndexOfAny(['/', '?', '#'], schemeEnd);
        string authority = pathStart >= 0 ? normalized[schemeEnd..pathStart] : normalized[schemeEnd..];

        bool hasExplicitPort = authority.StartsWith('[')
            ? authority.Contains("]:", StringComparison.Ordinal)
            : authority.Contains(':', StringComparison.Ordinal);

        return (uri, hasExplicitPort);
    }

    private static bool IsWildcardHost(string host)
    {
        return host is "0.0.0.0" or "::" or "[::]" or "*";
    }
}