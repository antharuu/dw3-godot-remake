using System.Diagnostics;
using System.Globalization;
using Dw3Production;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class WindowsExtractorJobTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void JobSetupFailureStopsOnlyTheOwnedExtractor(int failurePoint)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new WindowsLauncherFixture();
        string executable = Path.Combine(fixture.Bin, "extractor.exe");
        File.Copy(Path.Combine(fixture.Bin, "Fake.exe"), executable);
        File.WriteAllText(Path.Combine(fixture.Bin, "schema.txt"), Dw3.Data.DataPackSchema.Version.ToString(CultureInfo.InvariantCulture));
        File.WriteAllText(Path.Combine(fixture.Bin, "extract.gate"), string.Empty);
        var launcher = new SystemExtractorLauncher(executable);
        using Process sentinel = StartSentinel(fixture);
        try
        {
            using var extractor = (SystemExtractorProcess)launcher.Launch(Path.Combine(fixture.Root, "missing.cue"), Path.Combine(fixture.Root, "out"));
            try
            {
                Assert.False(extractor.Process.HasExited);
                Assert.False(sentinel.HasExited);
                Func<WindowsTestJob> create = () => failurePoint == 0 ? throw new InvalidOperationException("injected create") : new WindowsTestJob();
                Action<WindowsTestJob, Process> assign = (job, process) => InjectAssignmentFailure(job, process, failurePoint);
                Assert.Throws<InvalidOperationException>(() => WindowsExtractorJobRunner.Run(extractor.Process, create, assign, _ => { }));
                Assert.True(extractor.Process.HasExited, "The gated extractor survived job setup failure.");
                Assert.False(sentinel.HasExited);
            }
            finally
            {
                StopOwn(extractor.Process);
            }
        }
        finally
        {
            StopOwn(sentinel);
        }
    }

    private static void InjectAssignmentFailure(WindowsTestJob job, Process process, int failurePoint)
    {
        if (failurePoint == 2)
        {
            job.Assign(process);
        }

        throw new InvalidOperationException("injected assign");
    }

    private static Process StartSentinel(WindowsLauncherFixture fixture)
    {
        string marker = Path.Combine(fixture.Root, "setup-sentinel.pid");
        var info = new ProcessStartInfo(Path.Combine(fixture.Bin, "dotnet.exe")) { UseShellExecute = false, CreateNoWindow = true };
        info.Environment["FAKE_ORPHAN_MARKER"] = marker;
        info.Environment["FAKE_ORPHAN_CHILD"] = "1";
        Process sentinel = Process.Start(info)!;
        if (!SpinWait.SpinUntil(() => File.Exists(marker), 5000))
        {
            StopOwn(sentinel);
            sentinel.Dispose();
            throw new TimeoutException("Sentinel did not start.");
        }

        return sentinel;
    }

    private static void StopOwn(Process process)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            Assert.True(process.WaitForExit(5000));
        }
    }
}
