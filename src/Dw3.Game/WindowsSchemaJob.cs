using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Dw3Production;

/// <summary>Contains one Windows schema-check process tree independently of the game.</summary>
internal sealed class WindowsSchemaJob : IDisposable
{
    private readonly SafeFileHandle _handle;

    /// <summary>Initializes a new instance of the <see cref="WindowsSchemaJob"/> class.</summary>
    internal WindowsSchemaJob()
        : this(null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="WindowsSchemaJob"/> class with a job name.</summary>
    /// <param name="name">Optional Windows job name.</param>
    internal WindowsSchemaJob(string? name)
    {
        _handle = CreateJobObject(IntPtr.Zero, name);
        if (_handle.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        ExtendedLimits limits = default;
        limits.Basic.Flags = 0x2000;
        if (!SetInformationJobObject(_handle, 9, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>()))
        {
            int error = Marshal.GetLastWin32Error();
            _handle.Dispose();
            throw new Win32Exception(error);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _handle.Dispose();

    /// <summary>Assigns the gated shell before allowing it to start the extractor.</summary>
    /// <param name="process">The owned, gated shell.</param>
    internal void Assign(Process process)
    {
        if (!AssignProcessToJobObject(_handle, process.Handle))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    /// <summary>Stops all owned processes and waits until the job is empty.</summary>
    internal void TerminateAndWait()
    {
        if (!TerminateJobObject(_handle, 1))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(5))
        {
            Accounting accounting = default;
            if (!QueryInformationJobObject(_handle, 1, ref accounting, (uint)Marshal.SizeOf<Accounting>(), IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            if (accounting.ActiveProcesses == 0)
            {
                return;
            }

            Thread.Sleep(20);
        }

        throw new TimeoutException("Schema process job did not terminate.");
    }

    /// <summary>Creates an anonymous job.</summary>
    /// <param name="attributes">Optional security attributes.</param>
    /// <param name="name">Optional job name.</param>
    /// <returns>The job handle.</returns>
    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string? name);

    /// <summary>Assigns a process to the job.</summary>
    /// <param name="job">The job handle.</param>
    /// <param name="process">The process handle.</param>
    /// <returns>Whether assignment succeeded.</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

    /// <summary>Configures job limits.</summary>
    /// <param name="job">The job handle.</param>
    /// <param name="informationClass">The information class.</param>
    /// <param name="limits">The limits.</param>
    /// <param name="length">The byte length.</param>
    /// <returns>Whether configuration succeeded.</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int informationClass, ref ExtendedLimits limits, uint length);

    /// <summary>Stops the job's process tree.</summary>
    /// <param name="job">The job handle.</param>
    /// <param name="exitCode">The termination code.</param>
    /// <returns>Whether termination succeeded.</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    /// <summary>Reads the job accounting information.</summary>
    /// <param name="job">The job handle.</param>
    /// <param name="informationClass">The information class.</param>
    /// <param name="accounting">The output accounting.</param>
    /// <param name="length">The byte length.</param>
    /// <param name="returnLength">Optional output size.</param>
    /// <returns>Whether the query succeeded.</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryInformationJobObject(SafeFileHandle job, int informationClass, ref Accounting accounting, uint length, IntPtr returnLength);

    /// <summary>Windows job accounting information.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Accounting
    {
        /// <summary>Total user time.</summary>
        public long TotalUserTime;

        /// <summary>Total kernel time.</summary>
        public long TotalKernelTime;

        /// <summary>Period user time.</summary>
        public long ThisPeriodUserTime;

        /// <summary>Period kernel time.</summary>
        public long ThisPeriodKernelTime;

        /// <summary>Page faults.</summary>
        public uint PageFaultCount;

        /// <summary>Total process count.</summary>
        public uint TotalProcesses;

        /// <summary>Current process count.</summary>
        public uint ActiveProcesses;

        /// <summary>Terminated process count.</summary>
        public uint TerminatedProcesses;
    }

    /// <summary>Windows basic limit information.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        /// <summary>Process CPU limit.</summary>
        public long PerProcessUserTime;

        /// <summary>Job CPU limit.</summary>
        public long PerJobUserTime;

        /// <summary>Enabled limits.</summary>
        public uint Flags;

        /// <summary>Minimum working set.</summary>
        public UIntPtr MinimumWorkingSet;

        /// <summary>Maximum working set.</summary>
        public UIntPtr MaximumWorkingSet;

        /// <summary>Process limit.</summary>
        public uint ActiveProcessLimit;

        /// <summary>Processor affinity.</summary>
        public UIntPtr Affinity;

        /// <summary>Priority class.</summary>
        public uint PriorityClass;

        /// <summary>Scheduling class.</summary>
        public uint SchedulingClass;
    }

    /// <summary>Windows I/O accounting information.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        /// <summary>Read operations.</summary>
        public ulong ReadOperations;

        /// <summary>Write operations.</summary>
        public ulong WriteOperations;

        /// <summary>Other operations.</summary>
        public ulong OtherOperations;

        /// <summary>Read bytes.</summary>
        public ulong ReadBytes;

        /// <summary>Written bytes.</summary>
        public ulong WriteBytes;

        /// <summary>Other bytes.</summary>
        public ulong OtherBytes;
    }

    /// <summary>Windows extended limit information.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        /// <summary>Basic job limits.</summary>
        public BasicLimits Basic;

        /// <summary>I/O accounting.</summary>
        public IoCounters Io;

        /// <summary>Process memory limit.</summary>
        public UIntPtr ProcessMemoryLimit;

        /// <summary>Job memory limit.</summary>
        public UIntPtr JobMemoryLimit;

        /// <summary>Peak process memory.</summary>
        public UIntPtr PeakProcessMemory;

        /// <summary>Peak job memory.</summary>
        public UIntPtr PeakJobMemory;
    }
}
