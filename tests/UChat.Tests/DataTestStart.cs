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
        await MessageChecks.RunAsync(repo, repo);

        return TestKit.Summary();
    }
}
