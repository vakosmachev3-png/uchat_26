using Microsoft.Data.Sqlite;
using UChat.Data;
using static UChat.ConsoleTests.TestKit;

namespace UChat.ConsoleTests;

/// <summary>Card 2 verification: fresh-start directory/db creation, migrations and WAL.</summary>
internal static class StartupChecks
{
    public static async Task RunAsync()
    {
        Section("Startup on a fresh directory");

        string root = Path.Combine(Path.GetTempPath(), "uchat_startup_" + Guid.NewGuid().ToString("N")[..8]);
        string dbPath = Path.Combine(root, "nested", "uchat.db");
        Environment.SetEnvironmentVariable("UCHAT_DATA", dbPath);

        try
        {
            await Run("InitializeAsync creates the directory and uchat.db (UCHAT_DATA)", async () =>
            {
                Check(!Directory.Exists(root));
                await new SqliteChatRepository().InitializeAsync();
                Check(Directory.Exists(Path.GetDirectoryName(dbPath)!));
                Check(File.Exists(dbPath));
            });

            await Run("journal_mode is WAL", async () =>
            {
                await using var connection = new SqliteConnection($"Data Source={dbPath}");
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA journal_mode;";
                Check((string?)await command.ExecuteScalarAsync() == "wal");
            });

            await Run("Users and Messages tables exist after migration", async () =>
            {
                await using var connection = new SqliteConnection($"Data Source={dbPath}");
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('Users', 'Messages');";
                Check(Convert.ToInt32(await command.ExecuteScalarAsync()) == 2);
            });

            await Run("Users table has an Email column (and no PhoneNumber)", async () =>
            {
                await using var connection = new SqliteConnection($"Data Source={dbPath}");
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT name FROM pragma_table_info('Users');";
                var columns = new List<string>();
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    columns.Add(reader.GetString(0));
                Check(columns.Contains("Email") && !columns.Contains("PhoneNumber"));
            });

            await Run("InitializeAsync is safe to call again (nothing pending)", async () =>
                await new SqliteChatRepository().InitializeAsync());
        }
        finally
        {
            Environment.SetEnvironmentVariable("UCHAT_DATA", null);
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(root, recursive: true); } catch { /* best effort */ }
        }
    }
}
