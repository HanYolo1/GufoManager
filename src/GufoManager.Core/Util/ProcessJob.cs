using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GufoManager.Core.Util;

/// <summary>
/// A Windows job: everything a program starts belongs to it, and all of it ends when this is disposed, or when
/// Gufo Manager itself ends, however that happens.
/// </summary>
public sealed class ProcessJob : IDisposable
{
    private const int ExtendedLimit = 9;
    private const uint KillOnClose = 0x2000;
    private IntPtr _job;

    public ProcessJob()
    {
        _job = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero);
        if (_job == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        var limits = new Extended { Basic = new Basic { LimitFlags = KillOnClose } };
        if (!SetInformationJobObject(_job, ExtendedLimit, ref limits, Marshal.SizeOf<Extended>()))
        {
            int why = Marshal.GetLastWin32Error();
            Dispose();
            throw new Win32Exception(why);
        }
    }

    public void Add(Process p)
    {
        if (!AssignProcessToJobObject(_job, p.Handle)) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public void Dispose()
    {
        var job = Interlocked.Exchange(ref _job, IntPtr.Zero);
        if (job != IntPtr.Zero) CloseHandle(job);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Basic
    {
        public long PerProcessTime, PerJobTime;
        public uint LimitFlags;
        public UIntPtr MinWorkingSet, MaxWorkingSet;
        public uint ActiveProcesses;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Extended
    {
        public Basic Basic;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public UIntPtr ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateJobObjectW(IntPtr security, IntPtr name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(IntPtr job, int kind, ref Extended limits, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
