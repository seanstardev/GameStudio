using System;
using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace GameStudio.App
{
    // Active only while a click-through posting notice needs application-wide dismissal.
    internal sealed class AppClickMonitor : IDisposable
    {
        private readonly MouseProcedure _callback;
        private IntPtr _hook;
        private int _generation;
        private bool _disposed;
        public event Action? LeftClickEvt;
        public bool IsListening
            => _hook != IntPtr.Zero;

        public AppClickMonitor()
        {
            _callback = OnMouse;
        }

        public bool Start()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Dispatcher.UIThread.VerifyAccess();
            Stop();
            _hook = SetWindowsHookEx(14, _callback, GetModuleHandle(null), 0);

            return IsListening;
        }

        public void Stop()
        {
            _generation++;
            var hook = _hook;
            _hook = IntPtr.Zero;
            if (hook != IntPtr.Zero)
                UnhookWindowsHookEx(hook);
        }

        internal void ObserveWindowClick(IntPtr window)
        {
            if (IsListening == false || window == IntPtr.Zero)
                return;
            var root = GetAncestor(window, 2);
            GetWindowThreadProcessId(root, out var process);
            if (process != (uint)Environment.ProcessId)
                return;

            var generation = _generation;

            Dispatcher.UIThread.Post(() =>
            {
                if (IsListening && generation == _generation)
                    LeftClickEvt?.Invoke();
            }, DispatcherPriority.Input);
        }

        public void Dispose()
        {
            _disposed = true;
            Stop();
        }

        private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0 && message.ToInt64() is 0x0201 or 0x00A1)
            {
                var point = Marshal.PtrToStructure<NativePointDto>(data);
                ObserveWindowClick(WindowFromPoint(point));
            }

            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePointDto
        {
            public int X;
            public int Y;
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr MouseProcedure(int code, IntPtr message, IntPtr data);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int kind, MouseProcedure callback, IntPtr module, uint thread);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(NativePointDto point);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window, uint flags);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string? name);
    }
}
