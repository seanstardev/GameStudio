using System;
using System.IO;
using System.Runtime.InteropServices;

namespace GameStudio.Platform
{
    /// <summary>Requests recoverable removal through the macOS Trash.</summary>
    internal static class MacRecycleBin
    {
        internal static void Recycle(string folder)
        {
            // Loading Foundation registers its Objective-C classes before messaging them.
            HomeDirectory();
            var pool = Send(Class("NSAutoreleasePool"), Selector("new"));

            try
            {
                var text = SendText(Class("NSString"), Selector("stringWithUTF8String:"), NativeTrashText.Encode(folder));
                var url = SendPointer(Class("NSURL"), Selector("fileURLWithPath:"), text);
                var manager = Send(Class("NSFileManager"), Selector("defaultManager"));
                if (text == IntPtr.Zero || url == IntPtr.Zero || manager == IntPtr.Zero)
                    throw new IOException("Foundation could not identify the game folder.");
                if (Trash(manager, Selector("trashItemAtURL:resultingItemURL:error:"), url, out var result, out var error) == false)
                {
                    var description = error == IntPtr.Zero
                        ? "The filesystem does not support Trash."
                        : NativeTrashText.Read(Send(Send(error, Selector("localizedDescription")), Selector("UTF8String")));

                    throw new IOException(description + " No permanent-deletion fallback was attempted.");
                }
                if (result == IntPtr.Zero)
                    throw new IOException("Foundation did not confirm the resulting Trash item.");
            }
            finally
            {
                if (pool != IntPtr.Zero)
                    Send(pool, Selector("drain"));
            }
        }

        [DllImport("/System/Library/Frameworks/Foundation.framework/Foundation", EntryPoint = "NSHomeDirectory")]
        private static extern IntPtr HomeDirectory();

        [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
        private static extern IntPtr Class(string name);

        [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
        private static extern IntPtr Selector(string name);

        [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
        private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

        [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
        private static extern IntPtr SendPointer(IntPtr receiver, IntPtr selector, IntPtr value);

        [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
        private static extern IntPtr SendText(IntPtr receiver, IntPtr selector, [In] byte[] value);

        [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool Trash(IntPtr receiver, IntPtr selector, IntPtr url, out IntPtr resultingUrl, out IntPtr error);
    }
}
