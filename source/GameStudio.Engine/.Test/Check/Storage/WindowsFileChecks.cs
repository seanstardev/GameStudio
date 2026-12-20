using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using GameStudio.Engine;
using Microsoft.Win32.SafeHandles;

namespace GameStudio.EngineTests
{
    internal static class WindowsFileChecks
    {
        internal static async Task RunAsync()
        {
            if (OperatingSystem.IsWindows() == false)
            {
                Console.WriteLine("SKIP Windows directory-handle sharing regression on this OS.");

                return;
            }

            var root = Path.Combine(AppContext.BaseDirectory, "private-sharing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            try
            {
                var storage = new FileProjectStorage(root);
                var html = ContainerCodec.Write(ContainerChecks.Fixture());

                await File.WriteAllTextAsync(Path.Combine(root, "game.html"), html);
                using var session = await ProjectSession.OpenAsync(storage);
                var exports = new SourceExportStore(storage);

                await exports.EnsureAsync("reference");
                var source = Path.Combine(root, "source");

                Program.Check(Directory.Exists(source) == false, "Clean project upload creates no source folder");
                Directory.CreateDirectory(source);
                using (var held = HoldDirectory(source))
                {
                    var probe = Path.Combine(root, "source-rename-probe");

                    try
                    {
                        Directory.Move(source, probe);
                        Directory.Move(probe, source);
                        throw new InvalidOperationException(
                            "Windows sharing fixture failed to block the directory rename.");
                    }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                    {
                        Program.Check(true, "Real Windows directory handle reproduces old directory-swap restriction");
                    }

                    await session.ApplyAsync("diff-held-directory", Patch("b", "B"));

                    var refreshed = await exports.EnsureAsync("reference");

                    Program.Check(refreshed.Documents.Single(document => document.Path == "x.js").Text == "a\nB\nc\n", "Snapshot preparation succeeds while its directory cannot be renamed");
                }

                var legacy = Path.Combine(source, "project.txt");
                await File.WriteAllTextAsync(legacy, "stale");

                using (var blocked = new FileStream(legacy, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    await session.ApplyAsync("diff-blocked-export", Patch("c", "C"));
                    var current = await exports.EnsureAsync("reference");

                    Program.Check(current.Documents.Single(document => document.Path == "x.js").Text == "a\nB\nC\n",
                        "Upload sees applied changes while the old export is exclusively locked");
                }

                Program.Check(await File.ReadAllTextAsync(legacy) == "stale", "Legacy exports are left untouched");
                Program.Check(Directory.GetFiles(root, ".gamestudio-*.tmp", SearchOption.AllDirectories).Length == 0, "Real-disk commits remove owned temporary files");
            }
            finally
            {
                if (Path.GetDirectoryName(Path.GetFullPath(root)) != Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                    throw new InvalidOperationException(
                        "Windows sharing cleanup escaped its test output.");

                Directory.Delete(root, true);
            }
        }

        private static string Patch(string before, string after)
            => "*** Begin Patch\n*** Update File: x.js\n@@\n-" + before + "\n+" + after + "\n*** End Patch\n";

        private static SafeFileHandle HoldDirectory(string path)
        {
            var handle = CreateFile(path, 0x80000000, 3, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);

            if (handle.IsInvalid)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            return handle;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    }
}
