using System;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace GameStudio.App
{
    internal static class OwnedWindowVisibility
    {
        // Windows manages the main owner's direct popups. Repeat that operation for
        // deeper owners without ending Avalonia modal sessions or activating a child.
        public static void SetChildrenVisible(Window owner, bool visible)
        {
            ArgumentNullException.ThrowIfNull(owner);
            if (owner.TryGetPlatformHandle() is not { } handle)
                return;

            if (visible)
                ShowOwnedPopups(handle.Handle, true);

            foreach (var child in owner.OwnedWindows.ToArray())
                SetChildrenVisible(child, visible);

            if (visible == false)
                ShowOwnedPopups(handle.Handle, false);
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowOwnedPopups(IntPtr owner, [MarshalAs(UnmanagedType.Bool)] bool show);
    }
}
