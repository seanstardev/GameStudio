using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Platform
{
    /// <summary>Sends a deletion request to the Windows shell and collects its result.</summary>
    internal static class WindowsRecycleBin
    {
        internal static void Recycle(string folder)
            => RecycleWithReceiptAsync(folder).GetAwaiter().GetResult();

        internal static Task<string> RecycleWithReceiptAsync(string folder)
        {
            var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            var thread = new Thread(() =>
            {
                try { completion.TrySetResult(RecycleCore(folder)); }
                catch (Exception error) { completion.TrySetException(error); }
            }) { IsBackground = true, Name = "Game Studio Recycle Bin" };

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            return completion.Task;
        }

        private static string RecycleCore(string folder)
        {
            if (folder == null)
                throw new ArgumentNullException(nameof(folder));

            var drive = new DriveInfo(Path.GetPathRoot(folder)!);
            if (drive.DriveType != DriveType.Fixed || Environment.OSVersion.Version < new Version(6, 2))
                throw new PlatformNotSupportedException("Recycle Bin deletion requires a supported local drive. The game was not permanently deleted.");

            var id = typeof(IShellItem).GUID;
            // Keep the leaf intact so the Recycle Bin stores the original display name.
            if (folder.Length >= 260 && Path.GetDirectoryName(folder) is string parent)
                folder = Path.Combine(WindowsShellPath.ExistingDirectory(parent), Path.GetFileName(folder));

            ShellItem(folder, IntPtr.Zero, ref id, out var item);
            var type = Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"), true)!;
            IFileOperation? operation = null;
            var sink = new RecycleSink();

            try
            {
                operation = (IFileOperation)Activator.CreateInstance(type)!;
                // Move the directory as one item. Shell recursion can otherwise turn a deep child
                // into a permanent-delete request, which the progress sink must always veto.
                const uint noRecursion = 0x1000;

                // RECYCLEONDELETE, EARLYFAILURE, NOERRORUI, SILENT, NOCONFIRMATION, NO_CONNECTED_ELEMENTS.
                operation.SetOperationFlags(0x00080000 | 0x00100000 | 0x0400 | 0x0004 | 0x0010 | 0x2000 | noRecursion);
                operation.DeleteItem(item, sink);
                operation.PerformOperations();
                operation.GetAnyOperationsAborted(out var aborted);
                if (aborted || sink.Result < 0 || sink.RecycledPath == null)
                    throw new IOException("Windows could not confirm moving the game to the Recycle Bin. No permanent-deletion fallback was attempted.");

                return sink.RecycledPath;
            }
            catch (COMException error) when (sink.RefusedPermanentDelete && folder.Length >= 260)
            {
                throw new PathTooLongException(
                    "Windows refused to recycle this folder at its current path length. Use a shorter Game Studio location and try again. No permanent deletion was attempted.", error);
            }
            finally
            {
                if (operation != null)
                    Marshal.FinalReleaseComObject(operation);
                Marshal.FinalReleaseComObject(item);
                GC.KeepAlive(sink);
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHCreateItemFromParsingName", PreserveSig = false)]
        private static extern void ShellItem(string path, IntPtr context, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid id, out IntPtr value);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint kind, out IntPtr name);
            void GetAttributes(uint mask, out uint attributes);
            void Compare(IShellItem other, uint hint, out int order);
        }

        [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOperation
        {
            void Advise(IRecycleSink sink, out uint cookie);
            void Unadvise(uint cookie);
            void SetOperationFlags(uint flags);
            void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
            void SetProgressDialog(IntPtr dialog);
            void SetProperties(IntPtr properties);
            void SetOwnerWindow(IntPtr owner);
            void ApplyPropertiesToItem(IShellItem item);
            void ApplyPropertiesToItems(IntPtr items);
            void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IRecycleSink sink);
            void RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string name);
            void MoveItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name, IRecycleSink sink);
            void MoveItems(IntPtr items, IShellItem destination);
            void CopyItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name, IRecycleSink sink);
            void CopyItems(IntPtr items, IShellItem destination);
            void DeleteItem(IShellItem item, IRecycleSink sink);
            void DeleteItems(IntPtr items);
            void NewItem(IShellItem destination, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string template, IRecycleSink sink);
            void PerformOperations();
            void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
        }

        [ComVisible(true), Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IRecycleSink
        {
            [PreserveSig] int StartOperations();
            [PreserveSig] int FinishOperations(int result);
            [PreserveSig] int PreRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name);
            [PreserveSig] int PostRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, IShellItem? created);
            [PreserveSig] int PreMoveItem(uint flags, IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name);
            [PreserveSig] int PostMoveItem(uint flags, IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, IShellItem? created);
            [PreserveSig] int PreCopyItem(uint flags, IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name);
            [PreserveSig] int PostCopyItem(uint flags, IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, IShellItem? created);
            [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
            [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? created);
            [PreserveSig] int PreNewItem(uint flags, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name);
            [PreserveSig] int PostNewItem(uint flags, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string template, uint attributes, int result, IShellItem? created);
            [PreserveSig] int UpdateProgress(uint total, uint completed);
            [PreserveSig] int ResetTimer();
            [PreserveSig] int PauseTimer();
            [PreserveSig] int ResumeTimer();
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        private sealed class RecycleSink : IRecycleSink
        {
            internal bool RefusedPermanentDelete { get; private set; }
            internal int Result { get; private set; }
            internal string? RecycledPath { get; private set; }
            public int StartOperations()
                => 0;
            public int FinishOperations(int result)
            {
                Result = result;

                return 0;
            }
            public int PreRenameItem(uint flags, IShellItem item, string name)
                => unchecked((int)0x80004004);
            public int PostRenameItem(uint flags, IShellItem item, string name, int result, IShellItem? created)
                => 0;
            public int PreMoveItem(uint flags, IShellItem item, IShellItem destination, string name)
                => unchecked((int)0x80004004);
            public int PostMoveItem(uint flags, IShellItem item, IShellItem destination, string name, int result, IShellItem? created)
                => 0;
            public int PreCopyItem(uint flags, IShellItem item, IShellItem destination, string name)
                => unchecked((int)0x80004004);
            public int PostCopyItem(uint flags, IShellItem item, IShellItem destination, string name, int result, IShellItem? created)
                => 0;
            public int PreDeleteItem(uint flags, IShellItem item)
            {
                if ((flags & 0x80) != 0)
                    return 0;

                RefusedPermanentDelete = true;

                return unchecked((int)0x80004004);
            }
            public int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? created)
            {
                Result = result;
                if (result >= 0 && created != null)
                {
                    IntPtr text = IntPtr.Zero;

                    try
                    {
                        created.GetDisplayName(0x80058000, out text);
                        RecycledPath = Marshal.PtrToStringUni(text);
                    }
                    catch (Exception error) { Result = error.HResult; }
                    finally { if (text != IntPtr.Zero) Marshal.FreeCoTaskMem(text); }
                }

                return Result < 0
                    ? Result
                    : 0;
            }
            public int PreNewItem(uint flags, IShellItem destination, string name)
                => unchecked((int)0x80004004);
            public int PostNewItem(uint flags, IShellItem destination, string name, string template, uint attributes, int result, IShellItem? created)
                => 0;
            public int UpdateProgress(uint total, uint completed)
                => 0;
            public int ResetTimer()
                => 0;
            public int PauseTimer()
                => 0;
            public int ResumeTimer()
                => 0;
        }
    }
}
