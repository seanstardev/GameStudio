using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GameStudio.App.NativeUiTests
{
    internal static class FixtureProcessJob
    {
        private const uint KillOnJobClose = 0x2000;
        private const int ExtendedLimitInformation = 9;

        // This non-inheritable handle intentionally lives until process termination.
        // Closing it earlier would also terminate this harness. The OS closes it
        // on normal exit, unhandled failure or forced termination, killing its children.
        private static IntPtr _job;

        internal static void Attach()
        {
            if (_job != IntPtr.Zero)
                throw new InvalidOperationException(
                    "The fixture process already owns its cleanup job.");
            var job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            try
            {
                var limits = new ExtendedLimits { Basic = new BasicLimits { Flags = KillOnJobClose } };
                if (SetInformationJobObject(job, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>()) == false
                    || AssignProcessToJobObject(job, GetCurrentProcess()) == false)
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                _job = job;
            }
            finally
            {
                if (_job == IntPtr.Zero)
                    CloseHandle(job);
            }
        }

        internal static bool Contains(int processId)
        {
            using var process = Process.GetProcessById(processId);
            if (IsProcessInJob(process.Handle, _job, out var contained) == false)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            return contained;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            internal long ProcessTime;
            internal long JobTime;
            internal uint Flags;
            internal UIntPtr MinimumWorkingSet;
            internal UIntPtr MaximumWorkingSet;
            internal uint ActiveProcesses;
            internal UIntPtr Affinity;
            internal uint Priority;
            internal uint Scheduling;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            internal BasicLimits Basic;
            internal ulong ReadOperations;
            internal ulong WriteOperations;
            internal ulong OtherOperations;
            internal ulong ReadBytes;
            internal ulong WriteBytes;
            internal ulong OtherBytes;
            internal UIntPtr ProcessMemory;
            internal UIntPtr JobMemory;
            internal UIntPtr PeakProcessMemory;
            internal UIntPtr PeakJobMemory;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetInformationJobObject(IntPtr job, int informationClass, ref ExtendedLimits information, uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsProcessInJob(IntPtr process, IntPtr job, [MarshalAs(UnmanagedType.Bool)] out bool result);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
