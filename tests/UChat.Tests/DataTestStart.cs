using UChat.Data;

namespace UChat.ConsoleTests;

public class Program
{
    static async Task<int> Main()
    {
        //CreateDatabase();
        //return await TestCreationInFreshDir();
        return 0;
    }

    static async void CreateDatabase()
    {
        await new SqliteChatRepository().InitializeAsync();
    }

    static async Task<int> TestCreationInFreshDir()
    {
        await StartupChecks.RunAsync();
        return TestKit.Summary();
    }
}
