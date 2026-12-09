namespace UChat.ConsoleTests;

internal static class TestKit
{
    private static int _passed;
    private static int _failed;

    private sealed class CheckFailedException : Exception { }

    public static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"=== {title} ===");
    }

    public static void Check(bool condition)
    {
        if (!condition) throw new CheckFailedException();
    }

    public static async Task Run(string name, Func<Task> test)
    {
        try
        {
            await test();
            _passed++;
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (CheckFailedException)
        {
            _failed++;
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[FAIL] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[FAIL] {name} -> {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            Console.ResetColor();
        }
    }

    public static int Summary()
    {
        Console.WriteLine();
        Console.WriteLine($"Passed: {_passed}, Failed: {_failed}");
        return _failed == 0 ? 0 : 1;
    }
}
