using System.Diagnostics;

namespace FinTrack.E2E.Tests.Harness;

/// <summary>A process this run started, with its output in a log file. Only such a process is ever stopped.</summary>
internal sealed class SuiteProcess : IAsyncDisposable
{
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(30);

    private readonly Process process;
    private readonly StreamWriter log;
    private readonly Lock logLock = new();
    private readonly string logFile;
    private readonly string name;

    private SuiteProcess(string name, Process process, StreamWriter log, string logFile)
    {
        this.name = name;
        this.process = process;
        this.log = log;
        this.logFile = logFile;
    }

    /// <summary>The process ID.</summary>
    public int Id { get; private set; }

    /// <summary>Whether the process has ended and its output is closed.</summary>
    public bool Stopped { get; private set; }

    /// <summary>Starts <paramref name="tool"/>, found on the PATH, and appends its output to <paramref name="logFile"/>.</summary>
    public static SuiteProcess Start(string tool, IEnumerable<string> arguments, string folder, string logFile, Action<IDictionary<string, string?>>? environment = null)
    {
        var info = new ProcessStartInfo(Find(tool))
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        environment?.Invoke(info.Environment);

        var log = new StreamWriter(new FileStream(logFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        var process = new Process { StartInfo = info };
        var started = new SuiteProcess(tool, process, log, logFile);
        process.OutputDataReceived += (_, line) => started.Write(line.Data);
        process.ErrorDataReceived += (_, line) => started.Write(line.Data);
        try
        {
            process.Start();
        }
        catch
        {
            process.Dispose();
            log.Dispose();
            throw;
        }

        started.Id = process.Id;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return started;
    }

    /// <summary>Waits until <paramref name="ready"/> says yes; fails when the process ends first or the time is over.</summary>
    public async Task WaitUntilAsync(Func<CancellationToken, Task<bool>> ready, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        while (!await ready(cancellationToken))
        {
            if (process.HasExited)
            {
                throw new InvalidOperationException($"{name} ended with exit code {process.ExitCode} before it was ready. The end of {logFile}:\n{Tail()}");
            }

            if (watch.Elapsed > timeout)
            {
                throw new TimeoutException($"{name} was not ready after {timeout.TotalSeconds:0} seconds. The end of {logFile}:\n{Tail()}");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
        }
    }

    /// <summary>Stops the process, with its children when it still runs, and waits until it has ended and its output is closed.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Stopped)
        {
            return;
        }

        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
        }

        using var limit = new CancellationTokenSource(StopTimeout);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            throw new InvalidOperationException($"{name} (process {Id}) could not be stopped.");
        }

        Stopped = true;
        process.Dispose();
        lock (logLock)
        {
            log.Dispose();
        }
    }

    // Windows starts an .exe or a .cmd (npm's shims) only by its full name.
    private static string Find(string tool)
    {
        var names = OperatingSystem.IsWindows() ? new[] { $"{tool}.exe", $"{tool}.cmd" } : [tool];
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return folders.SelectMany(folder => names.Select(file => Path.Combine(folder.Trim('"'), file))).FirstOrDefault(File.Exists)
            ?? throw new InvalidOperationException($"'{tool}' is not on the PATH (docs/LOCAL-SETUP.md).");
    }

    private void Write(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (logLock)
        {
            if (!Stopped)
            {
                log.WriteLine(line);
            }
        }
    }

    private string Tail()
    {
        lock (logLock)
        {
            using var reader = new StreamReader(new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            return string.Join('\n', reader.ReadToEnd().Split('\n').TakeLast(30));
        }
    }
}
