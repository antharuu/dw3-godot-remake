using System.Diagnostics;

namespace Dw3.Game.Tests;

internal static class WindowsExtractorJobRunner
{
    public static void Run(Process process, Func<WindowsTestJob> create, Action<WindowsTestJob, Process> assign, Action<WindowsTestJob> body)
    {
        WindowsTestJob? job = null;
        bool assigned = false;
        try
        {
            job = create();
            assign(job, process);
            assigned = true;
            body(job);
        }
        finally
        {
            try
            {
                if (assigned)
                {
                    job!.TerminateAndWait();
                }
            }
            finally
            {
                try
                {
                    job?.Dispose();
                }
                finally
                {
                    StopOwned(process);
                }
            }
        }
    }

    private static void StopOwned(Process process)
    {
        if (process.HasExited)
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
            throw new TimeoutException("Owned extractor did not terminate.");
        }
    }
}
