using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class MissingPathChecks
    {
        internal static async Task RunAsync()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "private-missing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var missing = Path.Combine(root, "missing", "leaf.xml");
            var store = new FileProjectStorage(root);
            var throws = 0;

            void Count(object? sender, FirstChanceExceptionEventArgs args)
            {
                if (args.Exception is FileNotFoundException || args.Exception is DirectoryNotFoundException)
                    Interlocked.Increment(ref throws);
            }

            try
            {
                AppDomain.CurrentDomain.FirstChanceException += Count;

                try
                {
                    for (var index = 0; index < 20; index++)
                        AtomicFileIO.Check(root, missing);

                    await store.ReadAsync("state/transition.xml");

                    using var noStream = await store.OpenReadAsync("state/stage.xml");
                }
                finally
                {
                    AppDomain.CurrentDomain.FirstChanceException -= Count;
                }

                Program.Check(throws == 0, "Expected missing paths must not throw first-chance exceptions");
                var dangling = Path.Combine(root, "user");
                Directory.CreateSymbolicLink(dangling, Path.Combine(root, "absent-destination"));

                try
                {
                    Program.Expect<UnauthorizedAccessException>(() => AtomicFileIO.Check(root, Path.Combine(dangling, "slot.json")));
                    await WorkspaceFixture.ExpectAsync<UnauthorizedAccessException>(() => store.ReadAsync("user/slot.json"));

                    await WorkspaceFixture.ExpectAsync<UnauthorizedAccessException>(() => store.OpenReadAsync("user/slot.json"));
                }
                finally
                {
                    if ((File.GetAttributes(dangling) & FileAttributes.ReparsePoint) == 0)
                        throw new InvalidOperationException(
                            "Expected owned dangling link before unlinking.");

                    Directory.Delete(dangling);
                }
            }
            finally
            {
                if (Path.GetDirectoryName(Path.GetFullPath(root)) != Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar))
                    throw new InvalidOperationException(
                        "Missing-path fixture cleanup escaped test output.");

                Directory.Delete(root, true);
            }
        }
    }
}
