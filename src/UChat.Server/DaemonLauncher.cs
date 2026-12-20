using System.Diagnostics;
using System.Runtime.InteropServices;

namespace UChat.Server;

public static class DaemonLauncher
{
    public const string DefaultLogPath = "data/uchat_server.log";
    private const string _workerFlag = "--daemon-worker";
    private const string _foregroundFlag = "--foreground";
    private const string _readyPrefix = "--daemon-ready=";

    private const int StdInputHandle = -10, StdOutputHandle = -11, StdErrorHandle = -12;
    private const uint HandleFlagInherit = 1;

    public sealed record ParsedArgs(bool IsWorker, bool IsForeground, string? ReadyFile, string[] AppArgs);

    public static ParsedArgs ParseArgs(string[] args)
    {
        bool isWorker = false, isForeground = false;
        string? readyFile = null;
        var appArgs = new List<string>(args.Length);

        foreach (string arg in args)
        {
            if (arg == _workerFlag) isWorker = true;
            else if (arg == _foregroundFlag) isForeground = true;
            else if (arg.StartsWith(_readyPrefix, StringComparison.Ordinal)) readyFile = arg[_readyPrefix.Length..];
            else appArgs.Add(arg);
        }

        return new ParsedArgs(isWorker, isForeground, readyFile, [.. appArgs]);
    }

    public static int StartDetached(string[] appArgs, string? logPath = null, int timeoutSeconds = 15)
    {
        string fullLogPath = Path.GetFullPath(logPath ?? DefaultLogPath);
        EnsureParentDirectory(fullLogPath);

        string exe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Cannot determine executable path.");
        string readyFile = Path.Combine(Path.GetTempPath(), $"uchat-ready-{Guid.NewGuid():N}.tmp");

        List<string> childArgs = Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? [Path.GetFullPath(Environment.GetCommandLineArgs()[0]), .. appArgs, _workerFlag, $"{_readyPrefix}{readyFile}"]
            : [.. appArgs, _workerFlag, $"{_readyPrefix}{readyFile}"];

        var psi = new ProcessStartInfo
        {
            FileName = OperatingSystem.IsWindows() ? exe : "/bin/sh",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.CurrentDirectory
        };

        if (OperatingSystem.IsWindows())
        {
            // Worker gets private pipes instead of the caller's, so it can't keep the caller's pipes open.
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            foreach (string arg in childArgs) psi.ArgumentList.Add(arg);
        }
        else
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("log=\"$1\"; shift; exec \"$@\" </dev/null >>\"$log\" 2>&1");
            psi.ArgumentList.Add("_");
            psi.ArgumentList.Add(fullLogPath);
            psi.ArgumentList.Add(exe);
            foreach (string arg in childArgs) psi.ArgumentList.Add(arg);
        }

        try
        {
            List<IntPtr> hidden = OperatingSystem.IsWindows() ? MakeStdHandlesNonInheritable() : [];
            Process? child;
            try
            {
                child = Process.Start(psi);
            }
            finally
            {
                RestoreInheritable(hidden);
            }

            using (child)
            {
                if (child is null)
                {
                    Console.Error.WriteLine("Failed to start uchat_server daemon process.");
                    return 1;
                }

                if (OperatingSystem.IsWindows()) child.StandardInput.Close();

                long deadline = Environment.TickCount64 + (timeoutSeconds * 1000L);
                while (Environment.TickCount64 < deadline)
                {
                    if (File.Exists(readyFile)) return HandleReadyFile(readyFile, fullLogPath);
                    if (child.HasExited)
                    {
                        if (File.Exists(readyFile)) return HandleReadyFile(readyFile, fullLogPath);
                        Console.Error.WriteLine($"uchat_server exited unexpectedly (exit code {child.ExitCode}). Check {fullLogPath}.");
                        return 1;
                    }

                    Thread.Sleep(50);
                }

                Console.Error.WriteLine($"Timed out waiting for uchat_server to start. Check {fullLogPath}.");
                return 1;
            }
        }
        finally
        {
            TryDelete(readyFile);
            TryDelete(readyFile + ".part");
        }
    }

    public static void DetachWorkerSession(string? logPath = null)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            _ = setsid();
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            string fullLogPath = Path.GetFullPath(logPath ?? DefaultLogPath);
            EnsureParentDirectory(fullLogPath);
            var writer = TextWriter.Synchronized(new StreamWriter(
                File.Open(fullLogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            { AutoFlush = true });
            Console.SetOut(writer);
            Console.SetError(writer);
        }
    }

    public static void NotifyReady(string? readyFile, int pid, string message) =>
        WriteAtomic(readyFile, $"OK\n{pid}\n{message}");

    public static void NotifyFailed(string? readyFile, string error) =>
        WriteAtomic(readyFile, $"ERR\n{error}");

    private static int HandleReadyFile(string readyFile, string logPath)
    {
        string content = File.ReadAllText(readyFile);
        if (content.StartsWith("OK\n", StringComparison.Ordinal))
        {
            string[] parts = content.Split('\n', 3);
            Console.WriteLine(parts.Length >= 3 ? parts[2] : $"uchat_server started (PID: {parts[1]})");
            Console.WriteLine($"uchat_server logs: {logPath}");
            return 0;
        }

        string error = content.StartsWith("ERR\n", StringComparison.Ordinal) ? content[4..].Trim() : content.Trim();
        Console.Error.WriteLine($"Failed to start uchat_server: {error}");
        return 1;
    }

    private static void WriteAtomic(string? readyFile, string content)
    {
        if (string.IsNullOrWhiteSpace(readyFile)) return;
        string partFile = readyFile + ".part";
        File.WriteAllText(partFile, content);
        File.Move(partFile, readyFile, overwrite: true);
    }

    private static void EnsureParentDirectory(string filePath)
    {
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }

    private static List<IntPtr> MakeStdHandlesNonInheritable()
    {
        var changed = new List<IntPtr>();
        foreach (int id in new[] { StdInputHandle, StdOutputHandle, StdErrorHandle })
        {
            IntPtr h = GetStdHandle(id);
            if (h != IntPtr.Zero && h != new IntPtr(-1)
                && GetHandleInformation(h, out uint flags)
                && (flags & HandleFlagInherit) != 0
                && SetHandleInformation(h, HandleFlagInherit, 0))
            {
                changed.Add(h);
            }
        }

        return changed;
    }

    private static void RestoreInheritable(List<IntPtr> handles)
    {
        foreach (IntPtr h in handles) SetHandleInformation(h, HandleFlagInherit, HandleFlagInherit);
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int setsid();

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetHandleInformation(IntPtr hObject, out uint lpdwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);
}