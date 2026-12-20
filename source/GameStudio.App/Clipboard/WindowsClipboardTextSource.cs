using System;
using System.Runtime.InteropServices;

namespace GameStudio.App
{
    // Text reads belong to the clipboard worker. Sequence reads are nonblocking
    // and also establish request baselines without opening clipboard contents.
    /// <summary>Reads text and sequence information from the Windows clipboard.</summary>
    internal sealed class WindowsClipboardTextSource : IClipboardTextSource
    {
        public uint Sequence
            => GetClipboardSequenceNumber();

        public ClipboardTextReadDto Read()
        {
            if (OpenClipboard(IntPtr.Zero) == false)
                return new ClipboardTextReadDto(ClipboardTextReadStatusEnum.Busy, Sequence);

            try
            {
                if (IsClipboardFormatAvailable(13) == false)
                    return new ClipboardTextReadDto(ClipboardTextReadStatusEnum.Empty, Sequence);

                var handle = GetClipboardData(13);
                if (handle == IntPtr.Zero)
                    return new ClipboardTextReadDto(ClipboardTextReadStatusEnum.Unavailable, Sequence);

                var bytes = GlobalSize(handle).ToUInt64();
                if (bytes > (ulong)(DiffClipboardParser.MaxTextCharacters + 1) * 2)
                    return new ClipboardTextReadDto(ClipboardTextReadStatusEnum.TooLarge, Sequence);
                if (bytes < 2 || bytes % 2 != 0)
                    return new ClipboardTextReadDto(ClipboardTextReadStatusEnum.Unavailable, Sequence);

                var memory = GlobalLock(handle);
                if (memory == IntPtr.Zero)
                    return new ClipboardTextReadDto(ClipboardTextReadStatusEnum.Unavailable, Sequence);

                try
                {
                    var text = Marshal.PtrToStringUni(memory, checked((int)(bytes / 2)));

                    var end = text?.IndexOf('\0')
                        ?? -1;

                    if (text == null || end < 0)
                        return new ClipboardTextReadDto(ClipboardTextReadStatusEnum.Unavailable, Sequence);

                    return new ClipboardTextReadDto(ClipboardTextReadStatusEnum.Read, Sequence, text[..end]);
                }
                finally
                {
                    GlobalUnlock(handle);
                }
            }
            finally
            {
                CloseClipboard();
            }
        }

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool OpenClipboard(IntPtr owner);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("user32.dll")]
        private static extern IntPtr GetClipboardData(uint format);

        [DllImport("kernel32.dll")]
        private static extern UIntPtr GlobalSize(IntPtr memory);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalLock(IntPtr memory);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalUnlock(IntPtr memory);
    }
}
