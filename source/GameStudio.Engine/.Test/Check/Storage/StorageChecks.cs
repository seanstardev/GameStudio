using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class StorageChecks
    {
        internal static async Task RunAsync()
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "private-storage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var store = new FileProjectStorage(folder);
            var other = new FileProjectStorage(folder);
            var mutation = await store.AcquireMutationAsync();

            try
            {
                var original = Encoding.UTF8.GetBytes("first");
                await mutation.ReplaceAsync("game.html", original, null);

                original[0] = 0;
                var read = await store.ReadAsync("game.html");

                Program.Check(Encoding.UTF8.GetString(read!) == "first", "Storage owns input bytes");
                read![0] = 0;

                Program.Check(Encoding.UTF8.GetString((await store.ReadAsync("game.html"))!) == "first", "Storage returns independent snapshots");

                try
                {
                    await mutation.ReplaceAsync("game.html", Encoding.UTF8.GetBytes("bad"), "wrong");
                    throw new InvalidOperationException(
                        "Expected current-image rejection.");
                }
                catch (IOException)
                {
                    Program.Check(Encoding.UTF8.GetString((await store.ReadAsync("game.html"))!) == "first", "Expected-image guard preserves file");
                }

                await mutation.ReplaceAsync("game.html", Encoding.UTF8.GetBytes("second"), ContentIdentity.Hash(Encoding.UTF8.GetBytes("first")));

                Program.Check(Encoding.UTF8.GetString((await store.ReadAsync("game.html"))!) == "second", "Real existing-file atomic replacement");

                using var cancel = new CancellationTokenSource(100);

                try
                {
                    using var blocked = await other.AcquireMutationAsync(cancel.Token);
                    throw new InvalidOperationException(
                        "Expected project lease exclusion.");
                }
                catch (OperationCanceledException)
                {
                    Program.Check(true, "Different storage instances respect one project writer");
                }

                Program.Expect<UnauthorizedAccessException>(() => store.ReadAsync("../escape"));
                Program.Expect<UnauthorizedAccessException>(() => store.ReadAsync("source/project.txt"));
                Program.Expect<UnauthorizedAccessException>(() => ProjectResourcePolicy.ValidatePortablePath("COM¹.txt"));
                Program.Expect<UnauthorizedAccessException>(() => ProjectResourcePolicy.ValidatePortablePath("unsafe?name.js"));
                Program.Expect<UnauthorizedAccessException>(() => store.ReadAsync("source/documents/COM¹.txt"));
                Program.Expect<UnauthorizedAccessException>(() => store.ReadAsync("source/documents/unsafe?name.txt"));
                Program.Expect<UnauthorizedAccessException>(() => mutation.DeleteAsync("game.html", ContentIdentity.Hash(Encoding.UTF8.GetBytes("second"))));
                Program.Check(Directory.GetFiles(folder, ".gamestudio-*.tmp").Length == 0, "Only owned temporary files are removed");
            }
            finally
            {
                mutation.Dispose();
                await mutation.Completion;
            }

            Program.Expect<ObjectDisposedException>(() => mutation.ReplaceAsync("game.html", Encoding.UTF8.GetBytes("late"), null));

            var next = await other.AcquireMutationAsync();
            var pending = next.ReplaceAsync("state/pending/test.xml", Encoding.UTF8.GetBytes("patch"), null);
            next.Dispose();

            await pending;

            await next.Completion;

            Program.Check(Directory.GetFiles(folder, "*.lock").Single().EndsWith(".gamestudio-engine.lock", StringComparison.Ordinal), "Project lock identity retained");
            Program.Check(Encoding.UTF8.GetString((await store.ReadAsync("state/pending/test.xml"))!) == "patch", "Disposal drains admitted writes without canceling them");

            if (Path.GetFullPath(folder).StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase) == false)
                throw new InvalidOperationException(
                    "Private fixture cleanup escaped its test output.");

            Directory.Delete(folder, true);

            try
            {
                using var missing = await other.AcquireMutationAsync().WaitAsync(TimeSpan.FromSeconds(2));
                throw new InvalidOperationException(
                    "Expected missing root failure.");
            }
            catch (DirectoryNotFoundException)
            {
                Program.Check(true, "Non-contention IO failures never become endless lock retries");
            }
        }
    }
}
