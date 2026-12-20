using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GameStudio.Platform
{
    /// <summary>Encodes and reads text passed across native trash interfaces.</summary>
    internal static class NativeTrashText
    {
        internal static byte[] Encode(string value)
            => new UTF8Encoding(false, true).GetBytes(value + "\0");

        internal static string Read(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero)
                return "The system Trash operation failed.";
            var length = 0;
            while (length < 65536 && Marshal.ReadByte(pointer, length) != 0)
                length++;
            if (length == 65536)
                throw new IOException("The system returned an oversized Trash message.");
            var bytes = new byte[length];
            Marshal.Copy(pointer, bytes, 0, length);

            return Encoding.UTF8.GetString(bytes);
        }
    }
}
