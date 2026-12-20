using System;
using System.IO;
using System.Runtime.InteropServices;

namespace GameStudio.Platform
{
    /// <summary>Asks GIO to move a folder to Trash and reports failure if the volume cannot recycle it.</summary>
    internal static class LinuxRecycleBin
    {
        internal static void Recycle(string folder)
        {
            var file = NewFile(NativeTrashText.Encode(folder));
            if (file == IntPtr.Zero)
                throw new IOException("GIO could not identify the game folder.");
            var error = IntPtr.Zero;

            try
            {
                if (Trash(file, IntPtr.Zero, out error) == 0)
                {
                    var message = error == IntPtr.Zero
                        ? "The filesystem does not support Trash."
                        : NativeTrashText.Read(Marshal.PtrToStructure<TrashError>(error).Message);

                    throw new IOException(message + " No permanent-deletion fallback was attempted.");
                }
            }
            finally
            {
                if (error != IntPtr.Zero)
                    FreeError(error);
                Unref(file);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrashError
        {
            public uint Domain;
            public int Code;
            public IntPtr Message;
        }

        [DllImport("libgio-2.0.so.0", EntryPoint = "g_file_new_for_path")]
        private static extern IntPtr NewFile([In] byte[] path);

        [DllImport("libgio-2.0.so.0", EntryPoint = "g_file_trash")]
        private static extern int Trash(IntPtr file, IntPtr cancellation, out IntPtr error);

        [DllImport("libgobject-2.0.so.0", EntryPoint = "g_object_unref")]
        private static extern void Unref(IntPtr instance);

        [DllImport("libglib-2.0.so.0", EntryPoint = "g_error_free")]
        private static extern void FreeError(IntPtr error);
    }
}
