using UChat.Data;

namespace UChat.ConsoleTests;

public class Program
{
    // dotnet run                 -> all checks (startup, accounts, messages)
    // dotnet run -- seed         -> restart test, phase 1
    // dotnet run -- verify       -> restart test, phase 2 (run after stopping/restarting)
    static async Task<int> Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "all";

        if (mode is not ("all" or "seed" or "verify"))
        {
            Console.WriteLine("Usage: dotnet run [-- all|seed|verify]");
            return 2;
        }

        if (mode == "all")
            await StartupChecks.RunAsync();

        var repo = new SqliteChatRepository();
        await repo.InitializeAsync(); // creates the directory + applies migrations

        switch (mode)
        {
            case "seed":
                await PersistenceChecks.SeedAsync(repo, repo);
                break;
            case "verify":
                await PersistenceChecks.VerifyAsync(repo, repo);
                break;
            default:
                await AccountChecks.RunAsync(repo);
                await MessageChecks.RunAsync(repo, repo);
                break;
        }

        return TestKit.Summary();
    }
}
