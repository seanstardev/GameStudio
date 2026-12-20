using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ProjectSnapshotChecks
    {
        internal static async Task RunAsync()
        {
            var storage = new MemoryProjectStorage();
            var store = new ProjectSnapshotStore(storage);
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a++sAAAAASUVORK5CYII=");
            var first = await store.CaptureAsync(png);

            Program.Check((await store.ListAsync()).Single().IsLatest, "First snapshot is the protected root preview");

            var second = await store.CaptureAsync(png);
            var snapshots = await store.ListAsync();

            Program.Check(snapshots.Count == 2 && snapshots[0].Path == "studio/snap/" + ContentIdentity.Hash(png) + ".png" && snapshots[1].IsLatest,
                "Explicit Snap captures archive even identical images and show latest last");
            Program.Check(snapshots[0].TakenAtUtc == first.TakenAtUtc && second.TakenAtUtc > first.TakenAtUtc,
                "Archiving preserves the original PNG modified date in the Studio picker index");
            Program.Check((await store.ReadAsync(snapshots[0])).SequenceEqual(png), "Archived snapshot retains exact image bytes");
            var reads = storage.Reads.Count(path => path.EndsWith(".png"));

            await store.ListAsync();

            Program.Check(storage.Reads.Count(path => path.EndsWith(".png")) == reads, "Listing snapshot history reads only file metadata");
            await new ProjectPreviewStore(storage).SaveAsync(png);

            Program.Check((await store.ListAsync()).Count == 2, "Automatic identical preview saves do not add duplicate archives");
            await ExpectAsync<InvalidOperationException>(() => store.DeleteAsync(second, ContentIdentity.Hash(png)));

            await ExpectAsync<IOException>(() => store.ReadAsync(first));

            await ExpectAsync<IOException>(() => store.DeleteAsync(snapshots[0], "incorrect hash"));

            Program.Check((await store.ListAsync()).Count == 2, "Stale or incorrect delete requests preserve every image");
            await store.DeleteAsync(snapshots[0], ContentIdentity.Hash(png));

            Program.Check((await store.ListAsync()).Single().IsLatest && (await store.ReadAsync(second)).SequenceEqual(png),
                "Deleting an archive leaves the latest snapshot intact");

            storage.BeforeWrite = path =>
            {
                if (path == "snap.png")
                    throw new IOException(
                        "Injected root replacement failure");
            };

            await ExpectAsync<IOException>(() => store.CaptureAsync(png));

            Program.Check((await store.ReadAsync(second)).SequenceEqual(png), "Root replacement failure preserves the previous latest preview");
            Program.Check(storage.Writes.All(path => path.EndsWith(".png", StringComparison.Ordinal) || path == "studio/studio-state.xml"), "Snapshot capture writes only PNGs and the Studio index");
            Program.Expect<UnauthorizedAccessException>(() => ProjectResourcePolicy.ValidateFile("studio/snap/snapshots.xml"));
            Program.Expect<UnauthorizedAccessException>(() => ProjectResourcePolicy.ValidateFile("studio/snap/../1.png"));

            await WorkspaceAsync(png);

            await PinAsync(png);

            await RetentionAsync(png);
        }

        private static async Task RetentionAsync(byte[] png)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "snapshot-retention-" + Guid.NewGuid().ToString("N"));
            var archives = Path.Combine(root, "studio", "snap");
            Directory.CreateDirectory(archives);

            try
            {
                var storage = new FileProjectStorage(root);
                var store = new ProjectSnapshotStore(storage);
                var taken = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                for (var number = 1; number <= 13; number++)
                {
                    var path = Path.Combine(archives, number + ".png");
                    File.WriteAllBytes(path, png);
                    File.SetLastWriteTimeUtc(path, taken.AddMinutes(14 - number));
                }
                File.WriteAllText(Path.Combine(archives, "keep.txt"), "Unrelated file");

                await store.CaptureAsync(png);

                var snapshots = await store.ListAsync();
                Program.Check(snapshots.Count == 11 && snapshots.Last().IsLatest && snapshots.First().TakenAtUtc == taken.AddMinutes(4),
                    "Legacy snaps migrate by capture time, retaining the ten newest picker entries");
                Program.Check(Directory.GetFiles(archives, "*.png").Length == 1 && File.Exists(Path.Combine(archives, "keep.txt")),
                    "Identical PNGs share a single file and unrelated files survive");
                await store.CaptureAsync(png);
                snapshots = await store.ListAsync();
                Program.Check(snapshots.Count == 11 && snapshots.First().TakenAtUtc == taken.AddMinutes(5),
                    "Another capture evicts only the oldest picker entry");
                File.Delete(Path.Combine(root, snapshots.First().Path));
                Program.Check((await store.ListAsync()).Single().IsLatest, "Missing picker images are cleaned silently");
                Program.Check(File.ReadAllBytes(Path.Combine(root, "snap.png")).SequenceEqual(png), "Cleanup preserves the game preview");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        private static async Task WorkspaceAsync(byte[] png)
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("Snap game", fixture.Game);

            var project = await fixture.Workspace.OpenAsync("Snap game");

            try
            {
                var store = new ProjectSnapshotStore(project.Storage);
                var first = await store.CaptureAsync(png);

                await store.CaptureAsync(png);

                var snapshots = await store.ListAsync();
                Program.Check(snapshots.Count == 2 && snapshots.First().TakenAtUtc == first.TakenAtUtc,
                    "Workspace lifetime adapter forwards timestamp preservation without bypassing admission");
                var hash = await store.RetainAsync(snapshots.First());
                Program.Check((await store.ReadRetainedAsync(hash))!.SequenceEqual(png),
                    "Workspace forwards retention through the project storage boundary");
            }
            finally
            {
                await project.CloseAsync();
            }

            await ExpectAsync<ObjectDisposedException>(() => new ProjectSnapshotStore(project.Storage).CaptureAsync(png));
        }

        private static async Task PinAsync(byte[] png)
        {
            var storage = new MemoryProjectStorage();
            var store = new ProjectSnapshotStore(storage);
            var original = await store.CaptureAsync(png);
            var hash = await store.RetainAsync(original);
            var changed = png.ToArray();
            changed[^1] ^= 1;
            var latest = await store.CaptureAsync(changed);
            var archive = (await store.ListAsync()).First();
            Program.Check(await store.RetainAsync(archive) == hash, "Selecting a historic image keeps its identity");
            await store.DeleteAsync(archive, hash);

            await store.CollectAsync(new[] { hash });
            Program.Check((await store.ReadRetainedAsync(hash))!.SequenceEqual(png), "A prompt keeps a deleted picker image alive");
            Program.Check((await store.ListAsync()).Single().IsLatest && (await store.ReadAsync(latest)).SequenceEqual(changed),
                "Reusing an old snap never promotes it");
            await store.CollectAsync(Array.Empty<string>());
            Program.Check(await store.ReadRetainedAsync(hash) == null, "Final reference removal releases a retained image");
            await ExpectAsync<InvalidDataException>(() => store.ReadRetainedAsync("../bad"));
        }

        private static async Task ExpectAsync<T>(Func<Task> action) where T : Exception
        {
            try
            {
                await action();
            }
            catch (T)
            {
                Program.Check(true, "Snapshot safeguard rejects " + typeof(T).Name);

                return;
            }

            throw new InvalidOperationException(

                "Expected " + typeof(T).Name);
        }
    }
}
