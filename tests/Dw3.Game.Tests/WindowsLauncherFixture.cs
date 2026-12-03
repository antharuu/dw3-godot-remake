using System.Diagnostics;
using System.Globalization;

namespace Dw3.Game.Tests;

internal sealed class WindowsLauncherFixture : IDisposable
{
    private readonly string _root;
    private readonly string _bin;
    private readonly Dictionary<string, string> _environment;

    public WindowsLauncherFixture(string checkoutName = "checkout (spaces)")
    {
        string repository = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        string scratch = Environment.GetEnvironmentVariable("DW3_TEST_SCRATCH") ?? Path.GetTempPath();
        _root = Path.GetFullPath(Path.Combine(scratch, $"dw3 launcher (test) {Guid.NewGuid():N}", checkoutName));
        _bin = Path.Combine(_root, "fake tools (x64)");
        Directory.CreateDirectory(_bin);
        File.Copy(Path.Combine(repository, "run-windows.cmd"), Path.Combine(_root, "run-windows.cmd"));
        File.Copy(Path.Combine(repository, "global.json"), Path.Combine(_root, "global.json"));
        Directory.CreateDirectory(Path.Combine(_root, "tools"));
        File.Copy(Path.Combine(repository, "tools", "Run-WindowsBuild.ps1"), Path.Combine(_root, "tools", "Run-WindowsBuild.ps1"));
        string fake = Path.Combine(repository, "tests", "WindowsLauncherFake", "bin", "Debug", "net10.0");
        foreach (string file in Directory.GetFiles(fake))
        {
            File.Copy(file, Path.Combine(_bin, Path.GetFileName(file)));
        }

        File.Copy(Path.Combine(_bin, "Fake.exe"), Path.Combine(_bin, "dotnet.exe"));
        File.Copy(Path.Combine(_bin, "Fake.exe"), Path.Combine(_bin, "godot.exe"));
        _environment = new Dictionary<string, string>
        {
            ["PATH"] = _bin + Path.PathSeparator + Path.Combine(Environment.GetEnvironmentVariable("SystemRoot")!, "System32"),
            ["DW3_GODOT_BIN"] = Path.Combine(_bin, "godot.exe"),
            ["FAKE_LOG"] = Path.Combine(_root, "calls.txt"),
            ["FAKE_CWD_LOG"] = Path.Combine(_root, "cwd.txt"),
            ["FAKE_PROCESS_LOG"] = Path.Combine(_root, "process.txt"),
            ["FAKE_EXTRACTOR_LOG"] = Path.Combine(_root, "extractor.txt"),
            ["FAKE_BUILD_EXIT"] = "0",
            ["FAKE_EXTRACTOR_BUILD_EXIT"] = "0",
            ["FAKE_GODOT_EXIT"] = "0",
        };
    }

    public string Root => _root;

    public string? WorkingDirectory { get; set; }

    public bool UseRelativeScript { get; set; }

    public bool EnableDelayedExpansion { get; set; }

    public string CwdLog => Path.Combine(_root, "cwd.txt");

    public string Bin => _bin;

    public int TimeoutMilliseconds { get; set; } = 15000;

    public bool ObservedChildAliveBeforeKill { get; private set; }

    public string Trace => string.Join(" ; ", Directory.GetFiles(_root, "diag-trace-*").Select(File.ReadAllText));

    public string[] Calls => File.Exists(_environment["FAKE_LOG"]) ? File.ReadAllLines(_environment["FAKE_LOG"]) : [];

    public void Set(string name, string value) => _environment[name] = value;

    public void RemoveTool(string name) => File.Delete(Path.Combine(_bin, name + ".exe"));

    public void ClearCalls() => File.Delete(_environment["FAKE_LOG"]);

    public (int ExitCode, string Error) Run(params string[] args) =>
        RunRaw(string.Join(" ", args.Select(arg => "\"" + arg + "\"")));

    public (int ExitCode, string Error) RunRaw(string arguments)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("COMSPEC")!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            WorkingDirectory = WorkingDirectory ?? _root,
        };
        string script = UseRelativeScript ? "run-windows.cmd" : Path.Combine(_root, "run-windows.cmd");
        string expansion = EnableDelayedExpansion ? " /v:on" : string.Empty;
        start.Arguments = "/d" + expansion + " /s /c \"set /p _DW3_GATE= & \"" + script + "\" " + arguments + "\"";
        start.Environment.Clear();
        foreach (string name in new[] { "SystemRoot", "WINDIR", "TEMP", "TMP", "DOTNET_ROOT", "DOTNET_ROOT_X64", "PSModulePath" })
        {
            string? value = Environment.GetEnvironmentVariable(name);
            if (value is not null)
            {
                start.Environment[name] = value;
            }
        }

        foreach (var entry in _environment)
        {
            start.Environment[entry.Key] = entry.Value;
        }

        using var job = new WindowsTestJob();
        using Process process = Process.Start(start)!;
        try
        {
            job.Assign(process);
        }
        catch
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(5000);
            throw;
        }

        process.StandardInput.WriteLine("go");
        process.StandardInput.Close();
        Task<string> error = process.StandardError.ReadToEndAsync();
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(TimeoutMilliseconds))
        {
            string snapshot = "unavailable";
            try
            {
                snapshot = job.Snapshot();
                ObserveChild();
            }
            finally
            {
                job.TerminateAndWait();
                process.WaitForExit(5000);
            }

            bool pipesClosed = Task.WaitAll([error, output], 5000);
            string captured = pipesClosed ? $" stdout: {output.Result} stderr: {error.Result}" : " pipes remained open";
            string calls = string.Join(" ; ", Calls);
            throw new TimeoutException($"Windows launcher timed out after {TimeoutMilliseconds} ms.{captured} calls: {calls}; trace: {Trace}; job: {snapshot}");
        }

        job.TerminateAndWait();
        if (!Task.WaitAll([error, output], 5000))
        {
            throw new TimeoutException("Windows launcher pipes did not close after cleanup.");
        }

        return (process.ExitCode, error.Result);
    }

    public void Dispose()
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                Directory.Delete(Path.GetDirectoryName(_root)!, recursive: true);
                return;
            }
            catch (Exception error) when ((error is IOException || error is UnauthorizedAccessException) && clock.Elapsed < TimeSpan.FromSeconds(5))
            {
                Thread.Sleep(50);
            }
        }
    }

    private static bool TryReadPid(string marker, out int pid)
    {
        try
        {
            return int.TryParse(File.ReadAllText(marker), NumberStyles.None, CultureInfo.InvariantCulture, out pid) && pid > 0;
        }
        catch (IOException)
        {
            pid = 0;
            return false;
        }
    }

    private void ObserveChild()
    {
        if (!_environment.TryGetValue("FAKE_CHILD_MARKER", out string? marker) || !File.Exists(marker))
        {
            return;
        }

        int pid = 0;
        if (!SpinWait.SpinUntil(() => TryReadPid(marker, out pid), 5000))
        {
            throw new TimeoutException("Child PID was not published within five seconds.");
        }

        using Process child = Process.GetProcessById(pid);
        ObservedChildAliveBeforeKill = !child.HasExited;
    }
}
