using UChat.Data;

namespace UChat.ConsoleTests;

public class Program
{
    static async Task<int> Main()
    {
        await StartupChecks.RunAsync();

        var repo = new SqliteChatRepository();
        await repo.InitializeAsync(); // creates the directory + applies migrations

        await AccountChecks.RunAsync(repo);

        return TestKit.Summary();
    }
}
