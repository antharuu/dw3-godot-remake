using System.Diagnostics;
using System.Globalization;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class WindowsLauncherTests
{
    [Fact]
    public void ParentExitWithPipeHoldingChildIsBoundedAndCleaned()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture { TimeoutMilliseconds = 3000 };
        string marker = Path.Combine(fixture.Root, "orphan.pid");
        fixture.Set("FAKE_ORPHAN_MARKER", marker);
        Stopwatch timer = Stopwatch.StartNew();
        var result = fixture.Run();
        timer.Stop();
        Assert.True(File.Exists(marker));
        Assert.Equal("True", File.ReadAllText(marker + ".alive"));
        Assert.Equal(17, result.ExitCode);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(8), $"Elapsed: {timer.Elapsed}");
        int pid = int.Parse(File.ReadAllText(marker), CultureInfo.InvariantCulture);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));
    }

    [Fact]
    public void NormalExitWaitsForDetachedDescendantCleanup()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string marker = Path.Combine(fixture.Root, "detached.pid");
        fixture.Set("FAKE_DETACHED_MARKER", marker);
        Stopwatch timer = Stopwatch.StartNew();
        Assert.Equal(17, fixture.Run().ExitCode);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(8), $"Elapsed: {timer.Elapsed}");
        Assert.Equal("True", File.ReadAllText(marker + ".alive"));
        int pid = int.Parse(File.ReadAllText(marker), CultureInfo.InvariantCulture);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));
    }

    [Fact]
    public void TimeoutCleanupDoesNotKillUnrelatedProcess()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture { TimeoutMilliseconds = 3000 };
        string sentinelMarker = Path.Combine(fixture.Root, "sentinel.pid");
        var start = new ProcessStartInfo(Path.Combine(fixture.Bin, "dotnet.exe")) { UseShellExecute = false, CreateNoWindow = true };
        start.Environment["FAKE_ORPHAN_MARKER"] = sentinelMarker;
        start.Environment["FAKE_ORPHAN_CHILD"] = "1";
        start.Environment.Remove("FAKE_CHILD_MARKER");
        using Process sentinel = Process.Start(start)!;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => File.Exists(sentinelMarker), 5000));
            Assert.False(sentinel.HasExited);
            fixture.Set("FAKE_ORPHAN_MARKER", Path.Combine(fixture.Root, "orphan.pid"));
            Assert.Equal(17, fixture.Run().ExitCode);
            Assert.False(sentinel.HasExited);
        }
        finally
        {
            if (!sentinel.HasExited)
            {
                sentinel.Kill(entireProcessTree: true);
                Assert.True(sentinel.WaitForExit(5000));
            }
        }
    }

    [Fact]
    public void TimeoutHandlesPartiallyWrittenChildPid()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture { TimeoutMilliseconds = 2500 };
        string marker = Path.Combine(fixture.Root, "slow.pid");
        fixture.Set("FAKE_CHILD_MARKER", marker);
        fixture.Set("FAKE_SLOW_PID", "1");
        Assert.Throws<TimeoutException>(() => fixture.Run());
        Assert.True(File.Exists(marker + ".empty"));
        Assert.True(fixture.ObservedChildAliveBeforeKill);
        int pid = int.Parse(File.ReadAllText(marker), CultureInfo.InvariantCulture);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));
    }

    [Fact]
    public void TimeoutTerminatesTheSyntheticChildTree()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture { TimeoutMilliseconds = 3000 };
        string marker = Path.Combine(fixture.Root, "child.pid");
        fixture.Set("FAKE_CHILD_MARKER", marker);
        Assert.Throws<TimeoutException>(() => fixture.Run());
        Assert.True(File.Exists(marker), "The synthetic child did not start.");
        Assert.True(fixture.ObservedChildAliveBeforeKill, "The child detector did not see a live process before cleanup.");
        int pid = int.Parse(File.ReadAllText(marker), CultureInfo.InvariantCulture);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));
    }

    [Fact]
    public void BuildsUseCheckoutAsWorkingDirectoryWhenInvokedElsewhere()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        Assert.Equal(0, fixture.Run().ExitCode);
        Assert.All(File.ReadAllLines(fixture.CwdLog), cwd => Assert.Equal(fixture.Root, cwd));
        File.Delete(fixture.CwdLog);
        string other = Path.Combine(Path.GetDirectoryName(fixture.Root)!, "other directory");
        Directory.CreateDirectory(other);
        fixture.WorkingDirectory = other;
        Assert.Equal(0, fixture.Run().ExitCode);
        string[] directories = File.ReadAllLines(fixture.CwdLog);
        Assert.Equal(3, directories.Length);
        Assert.Equal(fixture.Root, directories[0]);
        Assert.Equal(fixture.Root, directories[1]);
        Assert.Equal(other, directories[2]);
    }

    [Fact]
    public void RelativePathResolvesSameDotnetBeforeAndAfterChangingDirectory()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string other = Path.Combine(Path.GetDirectoryName(fixture.Root)!, "other");
        string outsideTools = Path.Combine(other, "tools");
        string insideTools = Path.Combine(fixture.Root, "tools");
        Directory.CreateDirectory(outsideTools);
        Directory.CreateDirectory(insideTools);
        foreach (string file in Directory.GetFiles(fixture.Bin))
        {
            File.Copy(file, Path.Combine(outsideTools, Path.GetFileName(file)));
            File.Copy(file, Path.Combine(insideTools, Path.GetFileName(file)));
        }

        fixture.WorkingDirectory = other;
        fixture.Set("PATH", "tools;" + Path.Combine(Environment.GetEnvironmentVariable("SystemRoot")!, "System32"));
        Assert.Equal(0, fixture.Run().ExitCode);
        string[] processes = File.ReadAllLines(Path.Combine(fixture.Root, "process.txt"));
        Assert.Equal(3, processes.Length);
        Assert.Equal(Path.Combine(outsideTools, "dotnet.exe"), processes[0], ignoreCase: true);
        Assert.Equal(Path.Combine(outsideTools, "dotnet.exe"), processes[1], ignoreCase: true);
    }

    [Fact]
    public void RelativePathWrapperKeepsOriginalIdentity()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string other = Path.Combine(Path.GetDirectoryName(fixture.Root)!, "outside");
        string original = Path.Combine(other, "tools");
        string shadow = Path.Combine(fixture.Root, "tools");
        foreach (string directory in new[] { original, shadow })
        {
            string implementation = Path.Combine(directory, "impl");
            Directory.CreateDirectory(implementation);
            foreach (string file in Directory.GetFiles(fixture.Bin))
            {
                File.Copy(file, Path.Combine(implementation, Path.GetFileName(file)));
            }

            File.WriteAllText(Path.Combine(directory, "dotnet.cmd"), "@echo off\r\n\"%~dp0impl\\dotnet.exe\" %*\r\nexit /b %errorlevel%\r\n");
        }

        fixture.WorkingDirectory = other;
        fixture.Set("PATH", "tools;" + Path.Combine(Environment.GetEnvironmentVariable("SystemRoot")!, "System32"));
        Assert.Equal(0, fixture.Run().ExitCode);
        string[] processes = File.ReadAllLines(Path.Combine(fixture.Root, "process.txt"));
        Assert.Equal(3, processes.Length);
        Assert.Equal(Path.Combine(original, "impl", "dotnet.exe"), processes[0], ignoreCase: true);
        Assert.Equal(Path.Combine(original, "impl", "dotnet.exe"), processes[1], ignoreCase: true);
        Assert.Equal(new[] { fixture.Root, fixture.Root, other }, File.ReadAllLines(fixture.CwdLog));
    }

    [Fact]
    public void DotnetCommandWrapperIsNotBypassed()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string implementation = Path.Combine(fixture.Bin, "impl");
        Directory.CreateDirectory(implementation);
        foreach (string file in Directory.GetFiles(fixture.Bin))
        {
            File.Copy(file, Path.Combine(implementation, Path.GetFileName(file)));
        }

        fixture.RemoveTool("dotnet");
        File.WriteAllText(Path.Combine(fixture.Bin, "dotnet.cmd"), "@echo off\r\n\"%~dp0impl\\dotnet.exe\" %*\r\nexit /b %errorlevel%\r\n");
        Assert.Equal(0, fixture.Run().ExitCode);
        string[] processes = File.ReadAllLines(Path.Combine(fixture.Root, "process.txt"));
        Assert.Equal(3, processes.Length);
        Assert.Equal(Path.Combine(implementation, "dotnet.exe"), processes[0], ignoreCase: true);
        Assert.Equal(Path.Combine(implementation, "dotnet.exe"), processes[1], ignoreCase: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DotnetWrapperPreservesPercentCheckoutPaths(bool wrapperInsideCheckout)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture("checkout %TEMP% space") { UseRelativeScript = true };
        string wrapper = wrapperInsideCheckout ? fixture.Bin : Path.Combine(Path.GetDirectoryName(fixture.Root)!, "external tools");
        string implementation = Path.Combine(wrapper, "impl");
        Directory.CreateDirectory(implementation);
        foreach (string file in Directory.GetFiles(fixture.Bin))
        {
            File.Copy(file, Path.Combine(implementation, Path.GetFileName(file)));
        }

        fixture.RemoveTool("dotnet");
        File.WriteAllText(Path.Combine(wrapper, "dotnet.cmd"), "@echo off\r\n\"%~dp0impl\\dotnet.exe\" %*\r\nexit /b %errorlevel%\r\n");
        fixture.Set("PATH", wrapper + ";" + Path.Combine(Environment.GetEnvironmentVariable("SystemRoot")!, "System32"));
        var result = fixture.Run();
        Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}: {result.Error}");
        string[] calls = fixture.Calls;
        Assert.Equal(3, calls.Length);
        Assert.Equal($"dotnet build|{Path.Combine(fixture.Root, "src", "Dw3.Game", "Dw3.Game.csproj")}|--nologo", calls[0]);
        Assert.Equal($"dotnet build|{Path.Combine(fixture.Root, "src", "Dw3.Extractor", "Dw3.Extractor.csproj")}|--nologo", calls[1]);
        string[] directories = File.ReadAllLines(fixture.CwdLog);
        Assert.Equal(new[] { fixture.Root, fixture.Root, fixture.Root }, directories);
        string[] processes = File.ReadAllLines(Path.Combine(fixture.Root, "process.txt"));
        Assert.Equal(Path.Combine(implementation, "dotnet.exe"), processes[0], ignoreCase: true);
        Assert.Equal(Path.Combine(implementation, "dotnet.exe"), processes[1], ignoreCase: true);
    }

    [Theory]
    [InlineData("FAKE_BUILD_EXIT", "17", 17, 1)]
    [InlineData("FAKE_EXTRACTOR_BUILD_EXIT", "19", 19, 2)]
    [InlineData("FAKE_GODOT_EXIT", "23", 23, 3)]
    public void WrapperInPercentCheckoutPropagatesFailures(string variable, string value, int expected, int count)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture("checkout %TEMP% space") { UseRelativeScript = true };
        string implementation = Path.Combine(fixture.Bin, "impl");
        Directory.CreateDirectory(implementation);
        foreach (string file in Directory.GetFiles(fixture.Bin))
        {
            File.Copy(file, Path.Combine(implementation, Path.GetFileName(file)));
        }

        fixture.RemoveTool("dotnet");
        File.WriteAllText(Path.Combine(fixture.Bin, "dotnet.cmd"), "@echo off\r\n\"%~dp0impl\\dotnet.exe\" %*\r\nexit /b %errorlevel%\r\n");
        Assert.Equal(0, fixture.Run().ExitCode);
        string[] baseline = fixture.Calls;
        Assert.Equal(3, baseline.Length);
        fixture.ClearCalls();
        fixture.Set("ERRORLEVEL", "0");
        fixture.Set(variable, value);
        Assert.Equal(expected, fixture.Run().ExitCode);
        Assert.Equal(baseline.Take(count), fixture.Calls);
    }

    [Fact]
    public void BuildsBothProjectsAndForwardsArguments()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        var result = fixture.Run("--headless", "argument with spaces");
        Assert.Equal(0, result.ExitCode);
        string[] calls = fixture.Calls;
        Assert.Equal(3, calls.Length);
        Assert.Equal($"dotnet build|{Path.Combine(fixture.Root, "src", "Dw3.Game", "Dw3.Game.csproj")}|--nologo", calls[0]);
        Assert.Equal($"dotnet build|{Path.Combine(fixture.Root, "src", "Dw3.Extractor", "Dw3.Extractor.csproj")}|--nologo", calls[1]);
        Assert.Equal($"godot --path|{Path.Combine(fixture.Root, "src", "Dw3.Game")}|--rendering-driver|opengl3|--headless|argument with spaces", calls[2]);
    }

    [Fact]
    public void CheckoutWithPercentVariableSyntaxKeepsLiteralBuildPaths()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture("checkout %TEMP% space") { UseRelativeScript = true };
        var result = fixture.Run();
        Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}: {result.Error}");
        string[] calls = fixture.Calls;
        Assert.Equal(3, calls.Length);
        Assert.Equal($"dotnet build|{Path.Combine(fixture.Root, "src", "Dw3.Game", "Dw3.Game.csproj")}|--nologo", calls[0]);
        Assert.Equal($"dotnet build|{Path.Combine(fixture.Root, "src", "Dw3.Extractor", "Dw3.Extractor.csproj")}|--nologo", calls[1]);
    }

    [Fact]
    public void DelayedExpansionCallerPreservesBangPathAndEscapedArgument()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture("checkout !bang! space")
        {
            UseRelativeScript = true,
            EnableDelayedExpansion = true,
        };
        var result = fixture.RunRaw("\"bang^!mark\"");
        Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}: {result.Error}");
        string[] calls = fixture.Calls;
        Assert.Equal(3, calls.Length);
        Assert.Equal($"dotnet build|{Path.Combine(fixture.Root, "src", "Dw3.Game", "Dw3.Game.csproj")}|--nologo", calls[0]);
        Assert.Equal($"godot --path|{Path.Combine(fixture.Root, "src", "Dw3.Game")}|--rendering-driver|opengl3|bang!mark", calls[2]);
    }

    [Fact]
    public void QuotedCommandLineForwardsMetacharacters()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        var result = fixture.RunRaw("\"a&b\" \"caret^inside\" \"bang!mark\" \"spaces here\"");
        Assert.Equal(0, result.ExitCode);
        string[] calls = fixture.Calls;
        Assert.Equal(3, calls.Length);
        Assert.Equal($"godot --path|{Path.Combine(fixture.Root, "src", "Dw3.Game")}|--rendering-driver|opengl3|a&b|caret^inside|bang!mark|spaces here", calls[2]);
    }

    [Fact]
    public void DefaultAndOverrideExtractorReachGodot()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string log = Path.Combine(fixture.Root, "extractor.txt");
        Assert.Equal(0, fixture.Run().ExitCode);
        string expected = Path.Combine(fixture.Root, "src", "Dw3.Extractor", "bin", "Debug", "net10.0", "Dw3.Extractor.exe");
        Assert.Equal(expected, Assert.Single(File.ReadAllLines(log)));
        string custom = Path.Combine(fixture.Root, "custom extractor.exe");
        fixture.Set("DW3_EXTRACTOR", custom);
        Assert.Equal(0, fixture.Run().ExitCode);
        Assert.Equal(new[] { expected, custom }, File.ReadAllLines(log));
    }

    [Fact]
    public void FirstBuildFailureStopsBeforeExtractorAndGodot()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        Assert.Equal(0, fixture.Run().ExitCode);
        string[] baseline = fixture.Calls;
        Assert.Equal(3, baseline.Length);
        fixture.ClearCalls();
        fixture.Set("FAKE_BUILD_EXIT", "17");
        Assert.Equal(17, fixture.Run().ExitCode);
        Assert.Equal(baseline.Take(1), fixture.Calls);
    }

    [Fact]
    public void SecondBuildFailureStopsBeforeGodot()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        Assert.Equal(0, fixture.Run().ExitCode);
        string[] baseline = fixture.Calls;
        Assert.Equal(3, baseline.Length);
        fixture.ClearCalls();
        fixture.Set("FAKE_EXTRACTOR_BUILD_EXIT", "19");
        Assert.Equal(19, fixture.Run().ExitCode);
        Assert.Equal(baseline.Take(2), fixture.Calls);
    }

    [Fact]
    public void TimeoutIncludesCapturedDiagnosticsAfterCleanup()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture { TimeoutMilliseconds = 3000 };
        fixture.Set("FAKE_BUILD_DELAY_MS", "16000");
        TimeoutException error = Assert.Throws<TimeoutException>(() => fixture.Run());
        Assert.Contains("FAKE_BUILD_DELAY_STARTED", error.Message, StringComparison.Ordinal);
        Assert.Contains("3000 ms", error.Message, StringComparison.Ordinal);
        Assert.Contains("name=cmd", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("name=dotnet", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("handles=", error.Message, StringComparison.Ordinal);
        Assert.Single(fixture.Calls);
    }

    [Fact]
    public void AlternateSdkAllowsSlowBuildWithoutRelaxingResultChecks()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture { TimeoutMilliseconds = 60000 };
        string sdk = Path.Combine(fixture.Root, "alternate sdk");
        Directory.CreateDirectory(sdk);
        fixture.Set("DW3_DOTNET_SDK_ROOT", sdk);
        fixture.Set("DW3_LAUNCHER_TRACE", "1");
        fixture.Set("FAKE_TRACE_FILE", Path.Combine(fixture.Root, "diag-trace"));
        fixture.Set("FAKE_BUILD_DELAY_MS", "16000");
        var result = fixture.Run();
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(3, fixture.Calls.Length);
        Assert.StartsWith("dotnet build", fixture.Calls[0], StringComparison.Ordinal);
        Assert.StartsWith("dotnet build", fixture.Calls[1], StringComparison.Ordinal);
        Assert.StartsWith("godot", fixture.Calls[2], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("USERPROFILE")]
    [InlineData("HOME")]
    [InlineData("PSModulePath")]
    [InlineData("all")]
    public void DiagnosticBranchReportsAlternateSdkTraceOnGithubWindows(string profile)
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("DW3_RUN_CI_DIAGNOSTIC") != "1")
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture { TimeoutMilliseconds = 60000 };
        string sdk = Path.Combine(fixture.Root, "alternate sdk");
        Directory.CreateDirectory(sdk);
        fixture.Set("DW3_DOTNET_SDK_ROOT", sdk);
        fixture.Set("DW3_LAUNCHER_TRACE", "1");
        fixture.Set("FAKE_TRACE_FILE", Path.Combine(fixture.Root, "diag-trace"));
        foreach (string key in new[] { "USERPROFILE", "HOME", "PSModulePath" })
        {
            string? value = Environment.GetEnvironmentVariable(key);
            if ((profile == "all" || profile == key) && value is not null)
            {
                fixture.Set(key, value);
            }
        }

        var result = fixture.Run();
        Assert.Fail($"Diagnostic-only branch: profile={profile}; exit={result.ExitCode}; calls={string.Join(" ; ", fixture.Calls)}; stderr={result.Error}; fake={fixture.Trace}");
    }

    [Fact]
    public void FixturePreservesPowerShellModuleSearchPath()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string path = Path.Combine(fixture.Root, "module-path.txt");
        fixture.Set("FAKE_PSMODULE_LOG", path);
        Assert.Equal(0, fixture.Run().ExitCode);
        Assert.Equal(Environment.GetEnvironmentVariable("PSModulePath") ?? "<unset>", File.ReadAllText(path));
    }

    [Fact]
    public void ExplicitSdkRootUsesIsolatedSdkSelectionForBuilds()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string sdk = Path.Combine(fixture.Root, "alternate sdk");
        Directory.CreateDirectory(sdk);
        fixture.Set("DW3_DOTNET_SDK_ROOT", sdk);
        fixture.Set("DW3_LAUNCHER_TRACE", "1");
        fixture.Set("FAKE_TRACE_FILE", Path.Combine(fixture.Root, "diag-trace"));
        string configLog = Path.Combine(fixture.Root, "sdk-config.json");
        fixture.Set("FAKE_SDK_CONFIG_LOG", configLog);
        var result = fixture.Run();
        Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}: {result.Error}");
        string[] directories = File.ReadAllLines(fixture.CwdLog);
        Assert.Equal(3, directories.Length);
        Assert.NotEqual(fixture.Root, directories[0]);
        Assert.Equal(directories[0], directories[1]);
        Assert.Equal(fixture.Root, directories[2]);
        Assert.False(Directory.Exists(directories[0]));
        using var config = System.Text.Json.JsonDocument.Parse(File.ReadAllText(configLog));
        var selected = config.RootElement.GetProperty("sdk");
        Assert.Equal("10.0.113", selected.GetProperty("version").GetString());
        Assert.Equal("latestPatch", selected.GetProperty("rollForward").GetString());
        Assert.Equal(sdk, selected.GetProperty("paths")[0].GetString());
        Assert.Equal("$host$", selected.GetProperty("paths")[1].GetString());
    }

    [Theory]
    [InlineData("17", 17)]
    [InlineData("0", 2)]
    public void AlternateSdkCleanupFailurePreservesBuildError(string buildExit, int expectedExit)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string sdk = Path.Combine(fixture.Root, "alternate sdk");
        Directory.CreateDirectory(sdk);
        fixture.Set("DW3_DOTNET_SDK_ROOT", sdk);
        fixture.Set("DW3_LAUNCHER_TRACE", "1");
        fixture.Set("FAKE_TRACE_FILE", Path.Combine(fixture.Root, "diag-trace"));
        fixture.Set("FAKE_BUILD_EXIT", buildExit);
        fixture.Set("FAKE_EXTRACTOR_BUILD_EXIT", buildExit);
        string marker = Path.Combine(fixture.Root, "sdk-lock.pid");
        fixture.Set("FAKE_SDK_LOCK_MARKER", marker);
        var result = fixture.Run();
        string[] directories = File.ReadAllLines(fixture.CwdLog);
        string directory = directories[0];
        try
        {
            Assert.All(directories, item => Assert.Equal(directory, item));
            Assert.Equal("True", File.ReadAllText(marker + ".alive"));
            Assert.Equal(expectedExit, result.ExitCode);
            Assert.Contains("SDK_CLEANUP_FAILED", result.Error, StringComparison.Ordinal);
        }
        finally
        {
            Assert.StartsWith(Path.GetTempPath(), directory, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith("dw3-sdk-", Path.GetFileName(directory), StringComparison.Ordinal);
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("FAKE_BUILD_EXIT", 1)]
    [InlineData("FAKE_EXTRACTOR_BUILD_EXIT", 2)]
    public void NegativeBuildExitStopsAndIsPropagated(string variable, int count)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        fixture.Set(variable, "-2147450730");
        Assert.Equal(-2147450730, fixture.Run().ExitCode);
        Assert.Equal(count, fixture.Calls.Length);
    }

    [Fact]
    public void GodotDirectoryIsRejectedBeforeBuilds()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        Assert.Equal(0, fixture.Run().ExitCode);
        Assert.Equal(3, fixture.Calls.Length);
        fixture.ClearCalls();
        fixture.Set("DW3_GODOT_BIN", fixture.Root);
        var result = fixture.Run();
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("GODOT_REQUIRED", result.Error, StringComparison.Ordinal);
        Assert.Empty(fixture.Calls);
    }

    [Theory]
    [InlineData("FAKE_BUILD_EXIT", "17", 17)]
    [InlineData("FAKE_EXTRACTOR_BUILD_EXIT", "19", 19)]
    [InlineData("FAKE_GODOT_EXIT", "23", 23)]
    public void ExitCodeIsNotMaskedByInheritedErrorlevel(string variable, string value, int expected)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        fixture.Set("ERRORLEVEL", "0");
        fixture.Set(variable, value);
        Assert.Equal(expected, fixture.Run().ExitCode);
    }

    [Fact]
    public void GodotFailureIsPropagated()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        fixture.Set("FAKE_GODOT_EXIT", "23");
        Assert.Equal(23, fixture.Run().ExitCode);
        Assert.Equal(3, fixture.Calls.Length);
    }

    [Theory]
    [InlineData("dotnet", "DOTNET_REQUIRED")]
    [InlineData("godot", "GODOT_REQUIRED")]
    public void MissingToolReturnsTwoBeforeAnyBuild(string tool, string expected)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        Assert.Equal(0, fixture.Run().ExitCode);
        Assert.Equal(3, fixture.Calls.Length);
        fixture.ClearCalls();
        fixture.RemoveTool(tool);
        var result = fixture.Run();
        Assert.Equal(2, result.ExitCode);
        Assert.Contains(expected, result.Error, StringComparison.Ordinal);
        Assert.Empty(fixture.Calls);
    }
}
