using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GameStudio.Platform
{
    /// <summary>Resolves an existing short directory alias for Windows shell operations that require one.</summary>
    public static class WindowsShellPath
    {
        // Only ask Windows for an existing alias. Volumes without 8.3 names may return the original path.
        /// <summary>Returns the original directory when Windows cannot supply a usable existing short alias.</summary>
        public static string ExistingDirectory(string directory)
        {
            if (directory == null)
                throw new ArgumentNullException(nameof(directory));
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) == false || directory.Length < 3
                || directory[1] != ':' || directory[2] != '\\')
                return directory;

            var full = Path.GetFullPath(directory);
            var buffer = new StringBuilder(264);
            var length = GetShortPathName(@"\\?\" + full, buffer, buffer.Capacity);

            if (length == 0 || length >= buffer.Capacity)
                return directory;

            var alias = buffer.ToString();
            if (alias.StartsWith(@"\\?\", StringComparison.Ordinal))
                alias = alias.Substring(4);

            return alias.Length < full.Length
                ? alias
                : directory;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetShortPathNameW", ExactSpelling = true)]
        private static extern uint GetShortPathName(string path, StringBuilder buffer, int capacity);
    }
}
