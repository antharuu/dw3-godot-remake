using Dw3Production;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class SystemExtractorLauncherTests
{
    [Theory]
    [InlineData("custom-extractor")]
    [InlineData("other-extractor")]
    public void ExplicitOverrideIsSelectedWithoutChangingEnvironment(string value)
    {
        Assert.Equal(value, SystemExtractorLauncher.ResolveExtractorPath("root", value));
    }

    [Fact]
    public async Task BuiltExtractorCanStartWithSyntheticMissingDisc()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        string temporary = Path.Combine(Path.GetTempPath(), $"dw3-extractor-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporary);
        try
        {
            string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
            string name = OperatingSystem.IsWindows() ? "Dw3.Extractor.exe" : "Dw3.Extractor";
            string executable = Path.Combine(root, "src", "Dw3.Extractor", "bin", configuration, "net10.0", name);
            Assert.True(File.Exists(executable), $"Missing {configuration} extractor: {executable}");
            string disc = Path.Combine(temporary, "missing disc.cue");
            Assert.False(File.Exists(disc));
            var launcher = new SystemExtractorLauncher(executable);
            using var child = (SystemExtractorProcess)launcher.Launch(disc, Path.Combine(temporary, "output"));
            Task<string> output = child.Process.StandardOutput.ReadToEndAsync();
            try
            {
                Assert.True(child.Process.WaitForExit(30000), "Extractor timed out after 30 seconds.");
                Assert.Equal(1, child.Process.ExitCode);
                string json = await output.WaitAsync(TimeSpan.FromSeconds(5));
                using var document = System.Text.Json.JsonDocument.Parse(json);
                Assert.Equal("error", document.RootElement.GetProperty("event").GetString());
                Assert.Equal("DOMAIN_EXTRACTION_FAILED", document.RootElement.GetProperty("code").GetString());
                Assert.Equal("The zones extraction step failed with exit code 1.", document.RootElement.GetProperty("message").GetString());
            }
            finally
            {
                if (!child.Process.HasExited)
                {
                    child.Process.Kill(entireProcessTree: true);
                    child.Process.WaitForExit(5000);
                }
            }
        }
        finally
        {
            Directory.Delete(temporary, recursive: true);
        }
    }

    [Fact]
    public void LegacyExtractorFailureIsReportedToController()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var controller = new ExtractionController(new SystemExtractorLauncher("/bin/false"));
        string? failure = null;
        controller.Failed += message => failure = message;
        controller.Extract("/fake/disc.cue", "/fake/out");
        Assert.Equal(ExtractionState.Error, controller.State);
        Assert.Contains("schema", failure, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OldSchemaIsRejectedBeforeExtractCommand()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = Path.Combine(Path.GetTempPath(), $"dw3-old-extractor-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string executable = Path.Combine(root, "extractor");
        string marker = Path.Combine(root, "extracted");
        try
        {
            File.WriteAllText(executable, $"#!/bin/sh\nif [ \"$1\" = --schema-version ]; then printf '16\\n'; else touch '{marker}'; fi\n");
            File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var launcher = new SystemExtractorLauncher(executable);
            Assert.Throws<InvalidOperationException>(() => launcher.Launch("disc", "out"));
            Assert.False(File.Exists(marker));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SchemaCleanupFailureReachesControllerAndPreservesBothErrors(bool validSchema)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string executable = Path.Combine(fixture.Bin, "extractor.exe");
        File.Copy(Path.Combine(fixture.Bin, "Fake.exe"), executable);
        File.WriteAllText(Path.Combine(fixture.Bin, "schema.txt"), validSchema ? Dw3.Data.DataPackSchema.Version.ToString(System.Globalization.CultureInfo.InvariantCulture) : "-1");
        var launcher = CreateCleanupFailureLauncher(executable);
        var controller = new ExtractionController(launcher);
        string? failure = null;
        int failures = 0;
        controller.Failed += message =>
        {
            failure = message;
            failures++;
        };
        controller.Extract("missing.cue", Path.Combine(fixture.Root, "out"));
        Assert.Equal(ExtractionState.Error, controller.State);
        Assert.Equal(1, failures);
        Assert.Contains("synthetic cleanup timeout", failure, StringComparison.OrdinalIgnoreCase);
        if (!validSchema)
        {
            Assert.Contains("incompatible", failure, StringComparison.OrdinalIgnoreCase);
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => launcher.Launch("missing.cue", Path.Combine(fixture.Root, "out")));
            var aggregate = Assert.IsType<AggregateException>(error.InnerException);
            Assert.Contains(aggregate.InnerExceptions, item => item.Message.Contains("incompatible", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(aggregate.InnerExceptions, item => item.Message.Contains("synthetic cleanup timeout", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void SchemaJobCreationFailureDoesNotStartExtractor()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string executable = Path.Combine(fixture.Bin, "extractor.exe");
        File.Copy(Path.Combine(fixture.Bin, "Fake.exe"), executable);
        string marker = Path.Combine(fixture.Bin, "schema.block.pid");
        File.WriteAllText(Path.Combine(fixture.Bin, "schema.block"), string.Empty);
        var launcher = CreateInjectedLauncher(executable, CreateInvalidNamedJob, (job, process) => job.Assign(process));
        System.ComponentModel.Win32Exception error = Assert.Throws<System.ComponentModel.Win32Exception>(() => launcher.Launch("missing.cue", Path.Combine(fixture.Root, "out")));
        Assert.NotEqual(0, error.NativeErrorCode);
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public void SchemaJobAssignmentOsFailureStopsGatedShellBeforeExtractor()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string executable = Path.Combine(fixture.Bin, "extractor.exe");
        File.Copy(Path.Combine(fixture.Bin, "Fake.exe"), executable);
        string marker = Path.Combine(fixture.Bin, "schema.block.pid");
        File.WriteAllText(Path.Combine(fixture.Bin, "schema.block"), string.Empty);
        System.Diagnostics.Process? shell = null;
        try
        {
            var launcher = CreateInjectedLauncher(executable, () => new WindowsSchemaJob(), (job, gated) =>
            {
                shell = System.Diagnostics.Process.GetProcessById(gated.Id);
                using var exited = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c exit /b 0") { UseShellExecute = false, CreateNoWindow = true })!;
                Assert.True(exited.WaitForExit(5000));
                job.Assign(exited);
            });
            System.ComponentModel.Win32Exception error = Assert.Throws<System.ComponentModel.Win32Exception>(() => launcher.Launch("missing.cue", Path.Combine(fixture.Root, "out")));
            Assert.NotEqual(0, error.NativeErrorCode);
            Assert.NotNull(shell);
            Assert.True(shell.HasExited);
            Assert.False(File.Exists(marker));
        }
        finally
        {
            StopSynthetic(shell);
        }
    }

    [Fact]
    public void SchemaFailureAfterAssignmentStopsTheGatedShell()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string executable = Path.Combine(fixture.Bin, "extractor.exe");
        File.Copy(Path.Combine(fixture.Bin, "Fake.exe"), executable);
        string marker = Path.Combine(fixture.Bin, "schema.block.pid");
        File.WriteAllText(Path.Combine(fixture.Bin, "schema.block"), string.Empty);
        System.Diagnostics.Process? shell = null;
        try
        {
            var launcher = CreateInjectedLauncher(executable, () => new WindowsSchemaJob(), (job, gated) =>
            {
                shell = System.Diagnostics.Process.GetProcessById(gated.Id);
                job.Assign(gated);
                throw new System.ComponentModel.Win32Exception(5);
            });
            Assert.Throws<System.ComponentModel.Win32Exception>(() => launcher.Launch("missing.cue", Path.Combine(fixture.Root, "out")));
            Assert.NotNull(shell);
            Assert.True(shell.HasExited);
            Assert.False(File.Exists(marker));
        }
        finally
        {
            StopSynthetic(shell);
        }
    }

    [Fact]
    public void SchemaCheckRejectsOversizedOutputBeforeExtraction()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string executable = Path.Combine(fixture.Bin, "extractor.exe");
        File.Copy(Path.Combine(fixture.Bin, "Fake.exe"), executable);
        string marker = Path.Combine(fixture.Bin, "extracted.txt");
        File.WriteAllText(Path.Combine(fixture.Bin, "schema.txt"), Dw3.Data.DataPackSchema.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var launcher = new SystemExtractorLauncher(executable);
        using (var process = (SystemExtractorProcess)launcher.Launch("missing.cue", Path.Combine(fixture.Root, "out")))
        {
            Assert.True(process.Process.WaitForExit(5000));
            Assert.True(File.Exists(marker));
        }

        File.Delete(marker);
        File.WriteAllText(Path.Combine(fixture.Bin, "schema.oversize"), string.Empty);
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => launcher.Launch("missing.cue", Path.Combine(fixture.Root, "out")));
        Assert.Contains("schema output exceeds", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public async Task MarkerReadWaitsForTransientExclusiveLock()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string marker = Path.Combine(fixture.Bin, "locked.marker");
        await File.WriteAllTextAsync(marker, "123");
        Task<string> read;
        using (File.Open(marker, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            read = ReadMarkerAsync(marker);
            await Task.Delay(150);
            Assert.False(read.IsCompleted);
        }

        Assert.Equal("123", await read);
    }

    [Fact]
    public async Task SchemaTimeoutTerminatesTheLiveExtractor()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string executable = Path.Combine(fixture.Bin, "extractor.exe");
        File.Copy(Path.Combine(fixture.Bin, "Fake.exe"), executable);
        await File.WriteAllTextAsync(Path.Combine(fixture.Bin, "schema.block"), string.Empty);
        var launcher = new SystemExtractorLauncher(executable);
        Task<IExtractorProcess> run = Task.Run(() => launcher.Launch("missing.cue", Path.Combine(fixture.Root, "out")));
        string marker = Path.Combine(fixture.Bin, "schema.block.pid");
        System.Diagnostics.Process? process = null;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => File.Exists(marker), 5000));
            int pid = int.Parse(await ReadMarkerAsync(marker), System.Globalization.CultureInfo.InvariantCulture);
            process = System.Diagnostics.Process.GetProcessById(pid);
            Assert.False(process.HasExited);
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await run.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.Contains("timed out", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.True(process.HasExited);
        }
        finally
        {
            await CleanupSchemaTestAsync(run, null, process);
        }
    }

    [Fact]
    public async Task SchemaCheckIsBoundedWhenDescendantKeepsStdoutOpen()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string executable = Path.Combine(fixture.Bin, "extractor.exe");
        File.Copy(Path.Combine(fixture.Bin, "Fake.exe"), executable);
        await File.WriteAllTextAsync(Path.Combine(fixture.Bin, "schema.txt"), Dw3.Data.DataPackSchema.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await File.WriteAllTextAsync(Path.Combine(fixture.Bin, "schema.orphan"), string.Empty);
        var launcher = new SystemExtractorLauncher(executable);
        Task<IExtractorProcess> run = Task.Run(() => launcher.Launch("missing.cue", Path.Combine(fixture.Root, "out")));
        string marker = Path.Combine(fixture.Bin, "schema.child.pid");
        System.Diagnostics.Process? child = null;
        System.Diagnostics.Process? sentinel = null;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => File.Exists(Path.Combine(fixture.Bin, "schema.parent.pid")), 5000));
            Assert.Equal("True", await ReadMarkerAsync(Path.Combine(fixture.Bin, "schema.child.alive")));
            int pid = int.Parse(await ReadMarkerAsync(marker), System.Globalization.CultureInfo.InvariantCulture);
            child = System.Diagnostics.Process.GetProcessById(pid);
            string sentinelMarker = Path.Combine(fixture.Bin, "schema.sentinel.pid");
            sentinel = StartSentinel(fixture, sentinelMarker);
            Assert.True(SpinWait.SpinUntil(() => File.Exists(sentinelMarker), 5000));
            Assert.False(sentinel.HasExited);
            Assert.False(child.HasExited);
            int parentId = int.Parse(await ReadMarkerAsync(Path.Combine(fixture.Bin, "schema.parent.pid")), System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(SpinWait.SpinUntil(() => ProcessHasExited(parentId), 5000));
            Assert.False(child.HasExited);
            Task completed = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(13)));
            Assert.Same(run, completed);
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await run);
            Assert.True(child.HasExited, "Schema descendant must be stopped before returning.");
            Assert.False(sentinel.HasExited, "The unrelated sentinel must survive schema cleanup.");
        }
        finally
        {
            await CleanupSchemaTestAsync(run, sentinel, child);
        }
    }

    [Fact]
    public async Task EarlyTestFailureStillStopsItsSyntheticProcess()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string marker = Path.Combine(fixture.Bin, "early.sentinel.pid");
        System.Diagnostics.Process? sentinel = null;
        System.Diagnostics.Process? witness = null;
        Task<IExtractorProcess> run = Task.FromException<IExtractorProcess>(new InvalidOperationException("synthetic schema failure"));
        try
        {
            sentinel = StartSentinel(fixture, marker);
            witness = System.Diagnostics.Process.GetProcessById(sentinel.Id);
            Assert.True(SpinWait.SpinUntil(() => File.Exists(marker), 5000));
            Assert.False(witness.HasExited);
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                try
                {
                    throw new InvalidOperationException("injected early failure");
                }
                finally
                {
                    await CleanupSchemaTestAsync(run, sentinel, null);
                    sentinel = null;
                }
            });
            Assert.True(witness.HasExited);
        }
        finally
        {
            StopSynthetic(sentinel);
            witness?.Dispose();
        }
    }

    [Fact]
    public void SchemaCheckAcceptsExtractorPathWithWindowsMetacharacters()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture("checkout %TEMP% & !bang! (space)");
        string executable = Path.Combine(fixture.Bin, "extractor.exe");
        File.Copy(Path.Combine(fixture.Bin, "Fake.exe"), executable);
        File.WriteAllText(Path.Combine(fixture.Bin, "schema.txt"), Dw3.Data.DataPackSchema.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var launcher = new SystemExtractorLauncher(executable);
        using var process = (SystemExtractorProcess)launcher.Launch("missing.cue", Path.Combine(fixture.Root, "out"));
        Assert.True(process.Process.WaitForExit(5000));
        Assert.Equal(0, process.Process.ExitCode);
        Assert.StartsWith("extract|--disc|missing.cue|", File.ReadAllText(Path.Combine(fixture.Bin, "extracted.txt")), StringComparison.Ordinal);
    }

    [Fact]
    public void WindowsOldSchemaIsRejectedBeforeExtractCommand()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string executable = Path.Combine(fixture.Bin, "extractor.exe");
        File.Copy(Path.Combine(fixture.Bin, "Fake.exe"), executable);
        string schema = Path.Combine(fixture.Bin, "schema.txt");
        string marker = Path.Combine(fixture.Bin, "extracted.txt");
        string disc = Path.Combine(fixture.Root, "synthetic missing disc.cue");
        string output = Path.Combine(fixture.Root, "output");
        File.WriteAllText(schema, Dw3.Data.DataPackSchema.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        File.WriteAllText(Path.Combine(fixture.Bin, "extract.gate"), string.Empty);
        var launcher = new SystemExtractorLauncher(executable);
        using (var process = (SystemExtractorProcess)launcher.Launch(disc, output))
        {
            WindowsExtractorJobRunner.Run(
                process.Process,
                () => new WindowsTestJob(),
                (job, child) => job.Assign(child),
                job =>
                {
                    File.WriteAllText(Path.Combine(fixture.Bin, "extract.go"), string.Empty);
                    WaitForFakeExtractor(process.Process, job, 10000);
                    Assert.Equal(0, process.Process.ExitCode);
                });
        }

        Assert.Equal($"extract|--disc|{disc}|--out|{output}|--progress|jsonl", File.ReadAllText(marker));
        File.Delete(marker);
        File.WriteAllText(schema, "-1");
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => launcher.Launch(disc, output));
        Assert.Contains("schema", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public void WindowsFakeExtractorTimeoutCleansItsDescendant()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string executable = Path.Combine(fixture.Bin, "extractor.exe");
        File.Copy(Path.Combine(fixture.Bin, "Fake.exe"), executable);
        File.WriteAllText(Path.Combine(fixture.Bin, "schema.txt"), Dw3.Data.DataPackSchema.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        File.WriteAllText(Path.Combine(fixture.Bin, "extract.block"), string.Empty);
        var launcher = new SystemExtractorLauncher(executable);
        using var process = (SystemExtractorProcess)launcher.Launch(Path.Combine(fixture.Root, "absent.cue"), Path.Combine(fixture.Root, "out"));
        WindowsExtractorJobRunner.Run(
            process.Process,
            () => new WindowsTestJob(),
            (job, child) => job.Assign(child),
            job =>
            {
                File.WriteAllText(Path.Combine(fixture.Bin, "extract.go"), string.Empty);
                string marker = Path.Combine(fixture.Bin, "extract.child.pid");
                Assert.True(SpinWait.SpinUntil(() => File.Exists(marker), 5000));
                int pid = int.Parse(File.ReadAllText(marker), System.Globalization.CultureInfo.InvariantCulture);
                using (var child = System.Diagnostics.Process.GetProcessById(pid))
                {
                    Assert.False(child.HasExited);
                }

                Assert.Throws<TimeoutException>(() => WaitForFakeExtractor(process.Process, job, 500));
                Assert.Throws<ArgumentException>(() => System.Diagnostics.Process.GetProcessById(pid));
                Assert.True(process.Process.HasExited);
            });
    }

    [Fact]
    public void LegacyExtractorIsRejectedBeforeExtraction()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var launcher = new SystemExtractorLauncher("/bin/false");
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => launcher.Launch("/fake/disc.cue", "/fake/out"));
        Assert.Contains("schema", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> ReadMarkerAsync(string path)
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return await File.ReadAllTextAsync(path);
            }
            catch (IOException) when (deadline.Elapsed < TimeSpan.FromSeconds(2))
            {
                await Task.Delay(20);
            }
        }
    }

    private static SystemExtractorLauncher CreateCleanupFailureLauncher(string path)
    {
        var constructor = typeof(SystemExtractorLauncher).GetConstructor(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null,
            [typeof(string), typeof(Func<WindowsSchemaJob>), typeof(Action<WindowsSchemaJob, System.Diagnostics.Process>), typeof(Action<WindowsSchemaJob>)],
            null);
        Assert.NotNull(constructor);
        Func<WindowsSchemaJob> create = () => new WindowsSchemaJob();
        Action<WindowsSchemaJob, System.Diagnostics.Process> assign = (job, process) => job.Assign(process);
        Action<WindowsSchemaJob> cleanup = job =>
        {
            job.TerminateAndWait();
            throw new TimeoutException("synthetic cleanup timeout");
        };
        return (SystemExtractorLauncher)constructor.Invoke([path, create, assign, cleanup]);
    }

    private static WindowsSchemaJob CreateInvalidNamedJob()
    {
        var constructor = typeof(WindowsSchemaJob).GetConstructor(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null,
            [typeof(string)],
            null);
        Assert.NotNull(constructor);
        try
        {
            return (WindowsSchemaJob)constructor.Invoke([@"invalid\nested\name"]);
        }
        catch (System.Reflection.TargetInvocationException error) when (error.InnerException is System.ComponentModel.Win32Exception)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private static SystemExtractorLauncher CreateInjectedLauncher(string path, Func<WindowsSchemaJob> create, Action<WindowsSchemaJob, System.Diagnostics.Process> assign)
    {
        var constructor = typeof(SystemExtractorLauncher).GetConstructor(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null,
            [typeof(string), typeof(Func<WindowsSchemaJob>), typeof(Action<WindowsSchemaJob, System.Diagnostics.Process>)],
            null);
        Assert.NotNull(constructor);
        return (SystemExtractorLauncher)constructor.Invoke([path, create, assign]);
    }

    private static System.Diagnostics.Process StartSentinel(WindowsLauncherFixture fixture, string marker)
    {
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(fixture.Bin, "dotnet.exe")) { UseShellExecute = false, CreateNoWindow = true };
        start.Environment["FAKE_CHILD_MARKER"] = marker;
        start.Environment["FAKE_CHILD"] = "1";
        return System.Diagnostics.Process.Start(start)!;
    }

    private static void StopSynthetic(System.Diagnostics.Process? process)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                Assert.True(process.WaitForExit(5000));
            }
        }
        finally
        {
            process.Dispose();
        }
    }

    private static async Task CleanupSchemaTestAsync(Task<IExtractorProcess> run, System.Diagnostics.Process? sentinel, System.Diagnostics.Process? child)
    {
        try
        {
            StopSynthetic(sentinel);
        }
        finally
        {
            try
            {
                StopSynthetic(child);
            }
            finally
            {
                await DrainSchemaRunAsync(run);
            }
        }
    }

    private static async Task DrainSchemaRunAsync(Task<IExtractorProcess> run)
    {
        try
        {
            (await run.WaitAsync(TimeSpan.FromSeconds(35))).Dispose();
        }
        catch (InvalidOperationException error)
        {
            Assert.NotNull(error.Message);
        }
    }

    private static bool ProcessHasExited(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static void WaitForFakeExtractor(System.Diagnostics.Process process, WindowsTestJob job, int timeout)
    {
        bool exited = process.WaitForExit(timeout);
        job.TerminateAndWait();
        if (!exited)
        {
            process.WaitForExit(5000);
            throw new TimeoutException("Fake extractor timed out.");
        }
    }
}
