using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace GameStudio.App
{
    // The marker stays outside the reset directory. Keep its exclusive handle until process exit.
    /// <summary>Holds exclusive access to the selected first-use or recovery test workspace for the application lifetime.</summary>
    internal sealed class TestWorkspace : IDisposable
    {
        private readonly FileStream _lease;
        public string Root { get; }
        public bool SeedRecovery { get; }

        public TestWorkspace(bool newUser, bool resume)
        {
            var tests = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "StudioTests"));
            RejectLink(tests);

            var profile = tests.CreateSubdirectory(newUser
                ? "NewUser"
                : "Recovery");

            RejectLink(profile);
            var marker = Path.Combine(profile.FullName, ".gamestudio-test");
            var content = new DirectoryInfo(Path.Combine(profile.FullName, "Content"));
            Root = content.FullName;
            var first = profile.EnumerateFileSystemInfos().Any() == false;
            if (first == false)
                RejectLink(new FileInfo(marker));

            _lease = new FileStream(marker, first
                ? FileMode.CreateNew
                : FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            try
            {
                // A reset interrupted by a browser lock must never resume as a partial workspace.
                var reset = resume == false || content.Exists == false || _lease.Length != 0;
                SeedRecovery = newUser == false && reset;
                if (reset)
                {
                    _lease.SetLength(1);
                    _lease.Flush(true);
                }
                if (content.Exists)
                {
                    RejectLink(content);
                    if (reset)
                        Reset(content);
                }
                content.Create();
                if (newUser)
                    MarkReady();
            }
            catch
            {
                _lease.Dispose();
                throw;
            }
        }

        private static void RejectLink(FileSystemInfo item)
        {
            if (item.Exists == false || item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Expected a Studio test directory with no links. Check " + item.FullName);
        }

        private static void Reset(DirectoryInfo content)
        {
            foreach (var entry in content.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
                RejectLink(entry);

            // WebView2 can briefly hold its profile open after the previous launch exits.
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    content.Delete(true);

                    return;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException
                    && attempt < 99 && Directory.Exists(content.FullName))
                {
                    Thread.Sleep(100);
                }
            }
        }

        public void MarkReady()
        {
            _lease.SetLength(0);
            _lease.Flush(true);
        }

        public void Dispose()
            => _lease.Dispose();
    }
}
