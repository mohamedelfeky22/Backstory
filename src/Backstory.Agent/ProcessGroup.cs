using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Backstory.Agent;

/// <summary>Holds an agent and everything it starts, so that all of it can die at once.</summary>
/// <remarks>
/// AC-10 gives one second for the agent process <b>and everything it started</b>, and
/// agents start things: a test run, a language server, a package manager.
/// <see cref="Process.Kill(bool)"/> walks a snapshot of children from the parent, which
/// needs the parent to still be running and to get there first.
/// <para>
/// A job object needs neither. With kill-on-close set, closing the handle terminates
/// every process in the job — including when Backstory is killed rather than closed, and
/// including a grandchild that reparented itself. It is the difference between a promise
/// kept when things go well and a guarantee.
/// </para>
/// <para>
/// <b>Platform gap, recorded rather than papered over.</b> This is Windows-only. On other
/// platforms the fallback is <see cref="Process.Kill(bool)"/> alone, which is a promise:
/// it covers Stop, and it does not cover Backstory being killed. Week 4 targets win-x64
/// (see research R3); a Unix implementation would use a process group and a signal to
/// its negated id, and is the first thing to write when another platform ships.
/// </para>
/// </remarks>
public sealed class ProcessGroup : IDisposable
{
    private readonly nint _handle;

    private ProcessGroup(nint handle) => _handle = handle;

    /// <summary>Whether a real job object is holding the tree, or only the fallback.</summary>
    public bool IsGuaranteed => _handle != 0;

    /// <summary>Creates a job that kills its members when this object is disposed.</summary>
    public static ProcessGroup Create()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new ProcessGroup(0);
        }

        return new ProcessGroup(CreateWindowsJob());
    }

    /// <summary>Puts a started process, and everything it goes on to start, in the job.</summary>
    /// <returns>False when the process could not be held — the fallback kill still applies.</returns>
    public bool Add(Process process)
    {
        if (_handle == 0 || !OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            return AssignProcessToJobObject(_handle, process.Handle);
        }
        catch (InvalidOperationException)
        {
            // The process exited between starting and being assigned. Nothing to hold.
            return false;
        }
    }

    public void Dispose()
    {
        if (_handle != 0 && OperatingSystem.IsWindows())
        {
            // Closing the last handle to a kill-on-close job terminates every process in
            // it. This is the line that makes "no orphan on app close" a guarantee.
            CloseHandle(_handle);
        }
    }

    [SupportedOSPlatform("windows")]
    private static nint CreateWindowsJob()
    {
        var job = CreateJobObject(0, 0);

        if (job == 0)
        {
            return 0;
        }

        var limits = new JobObjectExtendedLimitInformation
        {
            BasicLimitInformation = new JobObjectBasicLimitInformation
            {
                LimitFlags = JobObjectLimitKillOnJobClose,
            },
        };

        var size = Marshal.SizeOf<JobObjectExtendedLimitInformation>();
        var buffer = Marshal.AllocHGlobal(size);

        try
        {
            Marshal.StructureToPtr(limits, buffer, fDeleteOld: false);

            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformationClass, buffer, (uint)size))
            {
                CloseHandle(job);
                return 0;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return job;
    }

    private const int JobObjectExtendedLimitInformationClass = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;

    // DllImport rather than the newer LibraryImport, which requires AllowUnsafeBlocks —
    // a compiler switch this project should not need for four calls. Every signature
    // here is blittable (the job's name is passed as a null pointer rather than a
    // string), so there is nothing for either mechanism to marshal and both are equally
    // AOT-friendly.
    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "CreateJobObjectW")]
    private static extern nint CreateJobObject(nint attributes, nint name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(nint job, int infoClass, nint info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }
}
