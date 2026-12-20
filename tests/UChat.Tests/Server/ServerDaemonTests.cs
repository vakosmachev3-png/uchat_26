using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using UChat.Server.Routing;

namespace UChat.Tests.Server;

[Collection("Server")]
public sealed class ServerDaemonTests : IDisposable
{
    private static readonly Regex PidRegex = new(@"PID:\s*(\d+)", RegexOptions.Compiled);
    private readonly string _tempDir;
    private readonly List<int> _spawnedPids = [];

    public ServerDaemonTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"uchat_daemon_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        foreach (int pid in _spawnedPids)
        {
            TryKillProcess(pid);
        }

        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task NoArgs_PrintsUsage_AndExitsNonZero()
    {
        var ct = TestContext.Current.CancellationToken;

        var result = await RunServerAsync([], TimeSpan.FromSeconds(10), ct);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Usage: uchat_server <port>", result.StdErr);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("abc")]
    [InlineData("-1")]
    public async Task InvalidPort_PrintsUsage_AndExitsNonZero(string portArg)
    {
        var ct = TestContext.Current.CancellationToken;

        var result = await RunServerAsync([portArg], TimeSpan.FromSeconds(10), ct);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Usage: uchat_server <port>", result.StdErr);
    }

    [Fact]
    public async Task ValidPort_Detaches_PrintsLivePid_AndServesHealth()
    {
        var ct = TestContext.Current.CancellationToken;
        int port = GetFreePort();

        var result = await RunServerAsync([port.ToString()], TimeSpan.FromSeconds(20), ct);

        Assert.Equal(0, result.ExitCode);

        int pid = ExtractPid(result.StdOut);
        _spawnedPids.Add(pid);

        using var runningProcess = Process.GetProcessById(pid);
        Assert.False(runningProcess.HasExited);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        using var response = await http.GetAsync($"http://127.0.0.1:{port}{Endpoints.Health}", ct);
        string body = await response.Content.ReadAsStringAsync(ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", body);
    }

    [Fact]
    public async Task BusyPort_FailsWithoutBreakingExistingDaemon()
    {
        var ct = TestContext.Current.CancellationToken;
        int port = GetFreePort();

        var first = await RunServerAsync([port.ToString()], TimeSpan.FromSeconds(20), ct);
        Assert.Equal(0, first.ExitCode);
        int firstPid = ExtractPid(first.StdOut);
        _spawnedPids.Add(firstPid);

        var second = await RunServerAsync([port.ToString()], TimeSpan.FromSeconds(20), ct);
        Assert.NotEqual(0, second.ExitCode);
        Assert.False(string.IsNullOrWhiteSpace(second.StdErr));

        using var firstProcess = Process.GetProcessById(firstPid);
        Assert.False(firstProcess.HasExited);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        using var response = await http.GetAsync($"http://127.0.0.1:{port}{Endpoints.Health}", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private sealed record ProcessResult(int ExitCode, string StdOut, string StdErr);

    private async Task<ProcessResult> RunServerAsync(
        string[] args,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var psi = CreateStartInfo(args);

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to launch server process.");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

        try
        {
            await Task.WhenAll(process.WaitForExitAsync(timeoutCts.Token), stdoutTask, stderrTask);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            Assert.Fail($"uchat_server did not exit within {timeout.TotalSeconds}s (likely stayed in foreground).");
        }

        return new ProcessResult(process.ExitCode, await stdoutTask, await stderrTask);
    }

    private ProcessStartInfo CreateStartInfo(string[] args)
    {
        string serverDll = typeof(Program).Assembly.Location;
        string serverDir = Path.GetDirectoryName(serverDll)
            ?? throw new InvalidOperationException($"Cannot determine directory of '{serverDll}'.");
        string exeName = Path.GetFileNameWithoutExtension(serverDll)
            + (OperatingSystem.IsWindows() ? ".exe" : string.Empty);
        string exePath = Path.Combine(serverDir, exeName);

        var psi = new ProcessStartInfo
        {
            WorkingDirectory = _tempDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        if (File.Exists(exePath))
        {
            psi.FileName = exePath;
        }
        else
        {
            psi.FileName = "dotnet";
            psi.ArgumentList.Add(serverDll);
        }

        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        // Isolate child env from developer shell and UChatServerFactory.
        psi.Environment.Remove("UCHAT_PORT");
        psi.Environment.Remove("UCHAT_SERVER");
        psi.Environment.Remove("UCHAT_NO_DAEMON");
        psi.Environment["UCHAT_DATA"] = Path.Combine(_tempDir, "uchat.db");

        return psi;
    }

    private static int ExtractPid(string stdout)
    {
        Match match = PidRegex.Match(stdout);
        Assert.True(match.Success, $"Expected PID in stdout, got: '{stdout}'");
        return int.Parse(match.Groups[1].Value);
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Any, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void TryKillProcess(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
        }
    }
}