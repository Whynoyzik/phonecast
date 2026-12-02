using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PhoneCast
{
    /// <summary>Дочерний процесс в таком задании завершается вместе с PhoneCast, даже если PhoneCast упал.</summary>
    static class KillOnExitJob
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr attrs, string name);
        [DllImport("kernel32.dll")]
        static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);
        [DllImport("kernel32.dll")]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimits
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct IoCounters { public ulong a, b, c, d, e, f; }
        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimits
        {
            public BasicLimits Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        static IntPtr job = IntPtr.Zero;

        public static void Add(Process p)
        {
            try
            {
                if (job == IntPtr.Zero)
                {
                    job = CreateJobObject(IntPtr.Zero, null);
                    ExtendedLimits info = new ExtendedLimits();
                    info.Basic.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                    int size = Marshal.SizeOf(typeof(ExtendedLimits));
                    IntPtr mem = Marshal.AllocHGlobal(size);
                    Marshal.StructureToPtr(info, mem, false);
                    SetInformationJobObject(job, 9, mem, (uint)size); // JobObjectExtendedLimitInformation
                    Marshal.FreeHGlobal(mem);
                }
                AssignProcessToJobObject(job, p.Handle);
            }
            catch { /* не критично: при обычном выходе процесс всё равно завершается явно */ }
        }
    }
}
