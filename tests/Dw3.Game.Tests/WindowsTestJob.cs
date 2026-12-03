using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Dw3.Game.Tests;

public sealed partial class WindowsTestJob : IDisposable
{
    private readonly SafeFileHandle _handle;

    public WindowsTestJob()
    {
        _handle = CreateJobObject(IntPtr.Zero, null);
        if (_handle.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        ExtendedLimits limits = default;
        limits.Basic.Flags = 0x2000;
        if (!SetInformationJobObject(_handle, 9, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>()))
        {
            _handle.Dispose();
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public void Assign(Process process)
    {
        if (!AssignProcessToJobObject(_handle, process.Handle))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public string Snapshot()
    {
        IntPtr buffer = Marshal.AllocHGlobal(8 + (64 * IntPtr.Size));
        try
        {
            if (!QueryProcessIds(_handle, 3, buffer, (uint)(8 + (64 * IntPtr.Size)), IntPtr.Zero))
            {
                return $"job-query-error={Marshal.GetLastWin32Error()}";
            }

            int count = Marshal.ReadInt32(buffer, 4);
            var items = new List<string>();
            for (int i = 0; i < Math.Min(count, 64); i++)
            {
                int pid = (int)Marshal.ReadIntPtr(buffer, 8 + (i * IntPtr.Size));
                try
                {
                    using Process process = Process.GetProcessById(pid);
                    items.Add($"pid={pid},name={process.ProcessName},handles={process.HandleCount}");
                }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
                {
                    items.Add($"pid={pid},unavailable={error.GetType().Name}");
                }
            }

            return $"count={count} " + string.Join(" ; ", items);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void TerminateAndWait()
    {
        if (!TerminateJobObject(_handle, 1))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(5))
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

        throw new TimeoutException("Synthetic process job did not terminate.");
    }

    public void Dispose() => _handle.Dispose();

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateJobObject(IntPtr attributes, string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(SafeFileHandle job, int informationClass, ref ExtendedLimits limits, uint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryInformationJobObject(SafeFileHandle job, int informationClass, ref Accounting accounting, uint length, IntPtr returnLength);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryInformationJobObject", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryProcessIds(SafeFileHandle job, int informationClass, IntPtr buffer, uint length, IntPtr returnLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct Accounting
    {
        public long TotalUserTime;
        public long TotalKernelTime;
        public long ThisPeriodUserTime;
        public long ThisPeriodKernelTime;
        public uint PageFaults;
        public uint TotalProcesses;
        public uint ActiveProcesses;
        public uint TerminatedProcesses;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTime;
        public long PerJobUserTime;
        public uint Flags;
        public UIntPtr MinimumWorkingSet;
        public UIntPtr MaximumWorkingSet;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperations;
        public ulong WriteOperations;
        public ulong OtherOperations;
        public ulong ReadBytes;
        public ulong WriteBytes;
        public ulong OtherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public IoCounters Io;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemory;
        public UIntPtr PeakJobMemory;
    }
}
