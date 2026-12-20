using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace GameStudio.App
{
    internal sealed class TaskbarAttention : IDisposable
    {
        private readonly Window _owner;
        private bool _disposed;
        public bool IsFlashing { get; private set; }

        public TaskbarAttention(Window owner)
        {
            _owner = owner
                ?? throw new ArgumentNullException(nameof(owner));

            _owner.Activated += OnActivated;
            _owner.Closed += OnClosed;
        }

        public void Notify()
        {
            if (_disposed || _owner.IsActive || _owner.IsVisible == false || IsFlashing)
                return;

            // Flash only the taskbar, until Windows foregrounds this window.
            IsFlashing = Flash(2 | 12);
        }

        public void Stop()
        {
            if (IsFlashing == false)
                return;

            Flash(0);
            IsFlashing = false;
        }

        private bool Flash(uint flags)
        {
            var handle = _owner.TryGetPlatformHandle()?.Handle;
            if (OperatingSystem.IsWindows() == false || handle is null || handle == IntPtr.Zero)
                return false;

            var info = new FlashWindowInfo
            {
                Size = (uint)Marshal.SizeOf<FlashWindowInfo>(), Handle = handle.Value,
                Flags = flags, Count = uint.MaxValue, Timeout = 0
            };

            FlashWindowEx(ref info);

            return true;
        }

        private void OnActivated(object? sender, EventArgs args)
            => Stop();

        private void OnClosed(object? sender, EventArgs args)
            => Dispose();

        public void Dispose()
        {
            if (_disposed)
                return;

            Stop();
            _disposed = true;
            _owner.Activated -= OnActivated;
            _owner.Closed -= OnClosed;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FlashWindowInfo
        {
            public uint Size;
            public IntPtr Handle;
            public uint Flags;
            public uint Count;
            public uint Timeout;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FlashWindowEx(ref FlashWindowInfo info);
    }
}
