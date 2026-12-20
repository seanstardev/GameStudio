using System;
using System.IO;
using System.Runtime.InteropServices;

using GameStudio.Engine;

namespace GameStudio.Platform
{
    /// <summary>Routes recoverable deletion to the current desktop platform.</summary>
    public sealed class DesktopRecycleBin : IWorkspaceRecycleBin
    {
        public void Recycle(string folder)
        {
            if (folder == null)
                throw new ArgumentNullException(nameof(folder));
            if (Path.IsPathRooted(folder) == false || Directory.Exists(folder) == false)
                throw new IOException("The game folder is unavailable for recycling.");
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Create("ANDROID"))
                || Type.GetType("Android.App.Application, Mono.Android", false) != null)
                throw new PlatformNotSupportedException(
                    "This Android workspace has no granted system Trash service. The game was not permanently deleted.");
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                WindowsRecycleBin.Recycle(folder);
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                MacRecycleBin.Recycle(folder);
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                LinuxRecycleBin.Recycle(folder);
            else
                throw new PlatformNotSupportedException("No system Trash service is available. The game was not permanently deleted.");
        }
    }
}
