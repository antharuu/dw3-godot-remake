using System.Diagnostics;
using System.Text;

namespace Dw3Production;

/// <summary>
/// Production extractor launcher: spawns the Dw3.Extractor binary as a child process.
/// The game process only passes the disc path as a command-line argument;
/// it never opens the disc files itself.
/// </summary>
public sealed class SystemExtractorLauncher : IExtractorLauncher
{
    private readonly string _extractorBinary;
    private readonly Func<WindowsSchemaJob> _createSchemaJob;
    private readonly Action<WindowsSchemaJob, Process> _assignSchemaJob;
    private readonly Action<WindowsSchemaJob> _terminateSchemaJob;

    /// <summary>
    /// Initializes a new instance of the <see cref="SystemExtractorLauncher"/> class
    /// with the path to the Dw3.Extractor binary.
    /// </summary>
    /// <param name="extractorBinary">Absolute or relative path to the Dw3.Extractor executable.</param>
    public SystemExtractorLauncher(string extractorBinary)
        : this(extractorBinary, static () => new WindowsSchemaJob(), static (job, process) => job.Assign(process))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SystemExtractorLauncher"/> class with injectable job operations.</summary>
    /// <param name="extractorBinary">Extractor executable.</param>
    /// <param name="createSchemaJob">Factory for the Windows schema job.</param>
    /// <param name="assignSchemaJob">Assignment operation for the gated process.</param>
    internal SystemExtractorLauncher(string extractorBinary, Func<WindowsSchemaJob> createSchemaJob, Action<WindowsSchemaJob, Process> assignSchemaJob)
        : this(extractorBinary, createSchemaJob, assignSchemaJob, static job => job.TerminateAndWait())
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SystemExtractorLauncher"/> class with injectable cleanup.</summary>
    /// <param name="extractorBinary">Extractor executable.</param>
    /// <param name="createSchemaJob">Factory for the schema job.</param>
    /// <param name="assignSchemaJob">Assignment operation.</param>
    /// <param name="terminateSchemaJob">Termination operation.</param>
    internal SystemExtractorLauncher(string extractorBinary, Func<WindowsSchemaJob> createSchemaJob, Action<WindowsSchemaJob, Process> assignSchemaJob, Action<WindowsSchemaJob> terminateSchemaJob)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extractorBinary);
        ArgumentNullException.ThrowIfNull(createSchemaJob);
        ArgumentNullException.ThrowIfNull(assignSchemaJob);
        ArgumentNullException.ThrowIfNull(terminateSchemaJob);
        _extractorBinary = extractorBinary;
        _createSchemaJob = createSchemaJob;
        _assignSchemaJob = assignSchemaJob;
        _terminateSchemaJob = terminateSchemaJob;
    }

    /// <summary>
    /// Resolves the extractor binary path for the current environment.
    /// Prefers the <c>DW3_EXTRACTOR</c> environment variable (development override).
    /// Falls back to the debug build output path relative to <paramref name="repoRoot"/>.
    /// </summary>
    /// <param name="repoRoot">Root directory of the repository, used to construct the default debug output path.</param>
    /// <returns>Absolute or relative path to the Dw3.Extractor binary.</returns>
    public static string ResolveExtractorPath(string repoRoot)
    {
        return ResolveExtractorPath(repoRoot, Environment.GetEnvironmentVariable("DW3_EXTRACTOR"));
    }

    /// <inheritdoc/>
    public IExtractorProcess Launch(string discPath, string outputDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(discPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        EnsureSchemaMatches();

        var info = new ProcessStartInfo
        {
            FileName = _extractorBinary,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };

        // The disc path is passed as a command-line argument; the game process
        // never calls File.Open or any equivalent on it.
        info.ArgumentList.Add("extract");
        info.ArgumentList.Add("--disc");
        info.ArgumentList.Add(discPath);
        info.ArgumentList.Add("--out");
        info.ArgumentList.Add(outputDirectory);
        info.ArgumentList.Add("--progress");
        info.ArgumentList.Add("jsonl");

        Process process = Process.Start(info)
            ?? throw new InvalidOperationException("Failed to start the extractor process.");
        return new SystemExtractorProcess(process);
    }

    /// <summary>Resolves the extractor path with an explicit override.</summary>
    /// <param name="repoRoot">Root directory of the repository.</param>
    /// <param name="env">Optional executable override.</param>
    /// <returns>The selected extractor path.</returns>
    internal static string ResolveExtractorPath(string repoRoot, string? env)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        if (!string.IsNullOrWhiteSpace(env))
        {
            return env;
        }

        // Default: debug build produced by dotnet build Dw3.sln.
        string executable = OperatingSystem.IsWindows() ? "Dw3.Extractor.exe" : "Dw3.Extractor";
        return Path.Combine(repoRoot, "src", "Dw3.Extractor", "bin", "Debug", "net10.0", executable);
    }

    /// <summary>Stops the gated shell and its job, including setup-failure paths.</summary>
    /// <param name="job">The optional containing job.</param>
    /// <param name="process">The owned process.</param>
    /// <param name="assigned">Whether assignment succeeded.</param>
    /// <param name="terminate">Job termination operation.</param>
    private static void StopSchemaJob(WindowsSchemaJob? job, Process process, bool assigned, Action<WindowsSchemaJob> terminate)
    {
        if (job is null)
        {
            return;
        }

        if (!assigned && !process.HasExited)
        {
            process.Kill();
            if (!process.WaitForExit(5000))
            {
                throw new InvalidOperationException("Gated schema process did not terminate.");
            }
        }

        terminate(job);
    }

    /// <summary>Bounds and validates the output of the schema check.</summary>
    /// <param name="process">The owned process.</param>
    /// <param name="gated">Whether a containing job will stop the process.</param>
    private static void VerifySchemaOutput(Process process, bool gated)
    {
        using var cancellation = new CancellationTokenSource();
        var timer = Stopwatch.StartNew();
        Task<string> output = ReadSchemaOutputAsync(process.StandardOutput, cancellation.Token);
        string text;
        try
        {
            text = output.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            int remaining = Math.Max(0, 10000 - (int)timer.ElapsedMilliseconds);
            if (!process.WaitForExit(remaining))
            {
                throw new TimeoutException();
            }
        }
        catch (TimeoutException error)
        {
            cancellation.Cancel();
            StopDirectSchemaProcess(process, gated);
            throw new InvalidOperationException("Extractor schema check timed out. Rebuild the game and extractor.", error);
        }
        catch (InvalidOperationException)
        {
            cancellation.Cancel();
            StopDirectSchemaProcess(process, gated);
            throw;
        }

        string expected = Dw3.Data.DataPackSchema.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (process.ExitCode != 0 || !string.Equals(text.Trim(), expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Extractor schema is incompatible with runtime schema {expected}. Rebuild the game and extractor together.");
        }
    }

    /// <summary>Reads a bounded schema response.</summary>
    /// <param name="reader">The redirected standard output.</param>
    /// <param name="cancellation">Cancellation for a timed-out check.</param>
    /// <returns>The small schema response.</returns>
    private static async Task<string> ReadSchemaOutputAsync(StreamReader reader, CancellationToken cancellation)
    {
        char[] buffer = new char[256];
        var output = new StringBuilder();
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), cancellation).ConfigureAwait(false)) != 0)
        {
            if (output.Length + count > 1024)
            {
                throw new InvalidOperationException("Extractor schema output exceeds the 1024-character limit.");
            }

            output.Append(buffer, 0, count);
        }

        return output.ToString();
    }

    /// <summary>Stops a direct non-Windows process; Windows cleanup uses its job.</summary>
    /// <param name="process">The owned process.</param>
    /// <param name="gated">Whether a job owns the process.</param>
    private static void StopDirectSchemaProcess(Process process, bool gated)
    {
        if (gated || process.HasExited)
        {
            return;
        }

        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
            return;
        }

        if (!process.WaitForExit(5000))
        {
            throw new InvalidOperationException("Extractor schema process did not terminate.");
        }
    }

    /// <summary>Rejects missing, outdated, or incompatible extractors before they touch the disc.</summary>
    private void EnsureSchemaMatches()
    {
        using WindowsSchemaJob? job = OperatingSystem.IsWindows() ? _createSchemaJob() : null;
        ProcessStartInfo info = CreateSchemaStartInfo(job is not null);
        using Process process = Process.Start(info)
            ?? throw new InvalidOperationException("Unable to check extractor schema.");
        bool assigned = false;
        try
        {
            if (job is not null)
            {
                _assignSchemaJob(job, process);
                assigned = true;
                process.StandardInput.WriteLine("go");
                process.StandardInput.Close();
            }

            VerifySchemaOutput(process, job is not null);
        }
        catch (Exception initial)
        {
            try
            {
                StopSchemaJob(job, process, assigned, _terminateSchemaJob);
            }
            catch (Exception cleanup)
            {
                throw new InvalidOperationException($"Schema check failed: {initial.Message} Cleanup failed: {cleanup.Message}", new AggregateException(initial, cleanup));
            }

            throw;
        }

        try
        {
            StopSchemaJob(job, process, assigned, _terminateSchemaJob);
        }
        catch (TimeoutException cleanup)
        {
            throw new InvalidOperationException($"Schema cleanup failed: {cleanup.Message}", cleanup);
        }
    }

    /// <summary>Creates a gated Windows shell or a direct non-Windows process.</summary>
    /// <param name="gated">Whether a Windows job will contain the shell.</param>
    /// <returns>Schema-check start information.</returns>
    private ProcessStartInfo CreateSchemaStartInfo(bool gated)
    {
        var info = new ProcessStartInfo
        {
            FileName = gated ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : _extractorBinary,
            RedirectStandardOutput = true,
            RedirectStandardInput = gated,
            UseShellExecute = false,
            CreateNoWindow = gated,
        };
        if (gated)
        {
            info.Environment.Remove("_DW3_GATE");
            info.Environment["DW3_SCHEMA_EXE"] = _extractorBinary;
            info.Arguments = "/d /v:off /s /c \"set /p _DW3_GATE= && \"%DW3_SCHEMA_EXE%\" --schema-version\"";
        }
        else
        {
            info.ArgumentList.Add("--schema-version");
        }

        return info;
    }
}
