using Microsoft.Data.Sqlite;
using UChat.Data;

namespace UChat.Tests.Data;

internal sealed class TempDbScope : IAsyncDisposable
{
    private const string EnvVarName = "UCHAT_DATA";
    private readonly string? _previousUchatData;

    public string RootPath { get; }
    public string DataDirectory { get; }
    public string DbPath { get; }
    public SqliteChatRepository Repository { get; } = new();

    private TempDbScope(string prefix)
    {
        _previousUchatData = Environment.GetEnvironmentVariable(EnvVarName);
        RootPath = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N")[..8]);
        DataDirectory = Path.Combine(RootPath, "nested");
        DbPath = Path.Combine(DataDirectory, "uchat.db");
        Environment.SetEnvironmentVariable(EnvVarName, DataDirectory);
    }

    public static TempDbScope CreateUninitialized(string prefix = "uchat_test_") =>
        new(prefix);

    public static async Task<TempDbScope> CreateInitializedAsync(
        string prefix = "uchat_test_",
        CancellationToken cancellationToken = default)
    {
        var scope = new TempDbScope(prefix);
        try
        {
            await scope.Repository.InitializeAsync(cancellationToken);
            return scope;
        }
        catch
        {
            await scope.DisposeAsync();
            throw;
        }
    }

    public async Task<SqliteConnection> OpenConnectionAsync(
        bool foreignKeys = true,
        CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection($"Data Source={DbPath}");
        await connection.OpenAsync(cancellationToken);

        if (foreignKeys)
        {
            await using var pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA foreign_keys = ON;";
            await pragma.ExecuteNonQueryAsync(cancellationToken);
        }

        return connection;
    }

    public static string ToSqliteGuid(Guid id) => id.ToString("D").ToUpperInvariant();

    public ValueTask DisposeAsync()
    {
        Environment.SetEnvironmentVariable(EnvVarName, _previousUchatData);
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(RootPath))
                Directory.Delete(RootPath, recursive: true);
        }
        catch
        {
        }

        return ValueTask.CompletedTask;
    }
}