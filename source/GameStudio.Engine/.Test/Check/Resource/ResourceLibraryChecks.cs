using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ResourceLibraryChecks
    {
        public static async Task RunAsync()
        {
            var temporary = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            var root = Path.Combine(temporary, "GameStudio-resource-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "games", "Game"));
            File.WriteAllText(Path.Combine(root, "games", "Game", "game.html"), "Unchanged game");
            var library = new ResourceLibraryStore(root);
            var token = CancellationToken.None;
            var id = "resource-" + Guid.NewGuid().ToString("N");

            try
            {
                await library.CreateStagingAsync(id, token);
                var bytes = new byte[] { 0, 255, 17, 128, 42 };
                File.WriteAllBytes(library.StagedFile(id, "picture.png"), bytes);
                var reply = ResourceResponse.Parse("NAME: Picture\nDESCRIPTION: Test image\nPAYLOAD: DOWNLOAD\nFILE: picture.png\nURL: https://example.invalid/signed-secret\n");
                var bundle = await library.CompleteAsync(id, reply, "Fixture", token);
                var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a7x8AAAAASUVORK5CYII=");
                var preview = new ResourcePreviewStore(bundle);

                await preview.SaveAsync(png, png, token);
                Program.Check((await preview.ReadThumbnailAsync(token))!.SequenceEqual(png), "Resource icon metadata is read independently of payload files");
                var saved = await library.SaveAsync(bundle, "Picture", "Game", token);
                Program.Check(File.ReadAllBytes(Path.Combine(saved.Directory, ResourcePreviewStore.SnapshotName)).SequenceEqual(png)
                    && File.ReadAllBytes(Path.Combine(saved.Directory, ResourcePreviewStore.IconName)).SequenceEqual(png)
                    && saved.Files.Count == 1, "Saving copies both preview images without changing the resource payload list");
                File.WriteAllText(Path.Combine(saved.Directory, ResourcePreviewStore.IconName), "Damaged icon");
                Program.Check((await new ResourcePreviewStore(saved).ReadThumbnailAsync(token))!.SequenceEqual(png), "A damaged icon falls back to the full resource snapshot");

                await new ResourcePreviewStore(saved).SaveAsync(png, png, token);

                Program.Check(File.ReadAllBytes(saved.Files.Single().Path).SequenceEqual(bytes), "Resource library preserves arbitrary binary bytes");
                Program.Check(File.ReadAllText(Path.Combine(root, "games", "Game", "game.html")) == "Unchanged game", "Saving a resource never rewrites its game");
                Program.Check(File.ReadAllText(Path.Combine(saved.Directory, ".resource.json")).Contains("signed-secret") == false, "Saved resource metadata excludes signed download URLs");
                var global = await library.SaveAsync(bundle, "Global picture", null, token);
                Program.Check(saved.Directory == Path.Combine(root, "games", "Game", "resource", "Picture")
                    && global.Directory == Path.Combine(root, "resource", "Global picture"),
                    "Both saved resource scopes use the singular resource folder");
                Program.Check(Directory.Exists(Path.Combine(root, "resources")) == false
                    && Directory.Exists(Path.Combine(root, "games", "Game", "resources")) == false,
                    "Saving resources does not recreate retired plural folders");
                var globalPreview = new ResourcePreviewStore(global);
                var snapshotPath = Path.Combine(global.Directory, ResourcePreviewStore.SnapshotName);
                var iconPath = Path.Combine(global.Directory, ResourcePreviewStore.IconName);
                var older = DateTime.UtcNow.AddMinutes(-5);
                File.SetLastWriteTimeUtc(iconPath, older);
                File.SetLastWriteTimeUtc(snapshotPath, older);

                Program.Check((await globalPreview.ReadThumbnailAsync(token))!.SequenceEqual(bytes), "Newer raster payload replaces stale preview artwork");

                await globalPreview.SaveAsync(png, png, token);

                Program.Check((await globalPreview.ReadThumbnailAsync(token))!.SequenceEqual(png), "Recapturing identical artwork refreshes stale sidecars");

                var alternate = png.ToArray();
                alternate[alternate.Length - 1] ^= 1;
                File.WriteAllBytes(iconPath, alternate);
                File.SetLastWriteTimeUtc(iconPath, File.GetLastWriteTimeUtc(snapshotPath).AddSeconds(-1));

                Program.Check((await globalPreview.ReadThumbnailAsync(token))!.SequenceEqual(png), "A newer snapshot takes priority over the previous icon");

                var listed = await new ResourceLibraryStore(root).ListAsync("Game", token);
                Program.Check(listed.Count == 2 && listed[0].Scope == "Game" && listed[1].Scope == "Global", "Project and global resources survive a new store and remain grouped");
                Program.Check((await library.ListAsync("", token)).Single().Directory == global.Directory, "A workspace without a game can browse the global library");

                await ExpectAsync<IOException>(() => library.SaveAsync(bundle, "Picture", "Game", token));

                await ExpectAsync<ArgumentException>(() => library.SaveAsync(bundle, "../escape", "Game", token));

                using var canceled = new CancellationTokenSource();
                canceled.Cancel();

                await ExpectAsync<OperationCanceledException>(() => library.SaveAsync(bundle, "Canceled", null, canceled.Token));
                Program.Check(Directory.Exists(Path.Combine(root, "resource", "Canceled")) == false, "Canceled collection publishes no partial resource");

                await ExpectAsync<OperationCanceledException>(() => preview.SaveAsync(png, png, canceled.Token));

                await ExpectAsync<ArgumentException>(() => preview.SaveAsync(new byte[] { 1 }, png, token));
                Program.Check(File.ReadAllBytes(Path.Combine(bundle.Directory, ResourcePreviewStore.IconName)).SequenceEqual(png), "Canceled or invalid preview writes preserve the previous image");
                Directory.CreateDirectory(Path.Combine(root, "resource", "Broken"));
                File.WriteAllText(Path.Combine(root, "resource", "Broken", ".resource.json"), "{}");
                Program.Check((await library.ListAsync("Game", token)).Count == 2, "Incomplete foreign resource metadata is skipped without hiding valid entries");

                var metadata = File.ReadAllBytes(Path.Combine(saved.Directory, ".resource.json"));
                var renamed = await library.RenameAsync(saved, "Renamed picture", token);
                Program.Check(Directory.Exists(saved.Directory) == false && File.ReadAllBytes(renamed.Files.Single().Path).SequenceEqual(bytes), "Rename moves the bundle and remaps file paths without changing payload bytes");
                Program.Check(File.ReadAllBytes(Path.Combine(renamed.Directory, ".resource.json")).SequenceEqual(metadata), "Rename preserves provenance metadata byte for byte");
                Program.Check((await new ResourcePreviewStore(renamed).ReadThumbnailAsync(token))!.SequenceEqual(png), "Resource preview images survive rename and a fresh store");

                await ExpectAsync<IOException>(() => new ResourcePreviewStore(saved).SaveAsync(png, png, token));

                await ExpectAsync<IOException>(() => library.DeleteAsync(saved, token));
                Program.Check(library.IsGlobal(global) && library.IsGlobal(renamed) == false, "Saved destination is determined by the library path");
                Directory.CreateDirectory(Path.Combine(root, "games", "Global"));
                File.WriteAllText(Path.Combine(root, "games", "Global", "game.html"), "Second unchanged game");
                var namedGlobal = await library.SaveAsync(bundle, "Local picture", "Global", token);
                Program.Check(library.IsGlobal(namedGlobal) == false, "A project named Global is still a local resource destination");
                await library.DeleteAsync(namedGlobal, token);
                var reloaded = (await new ResourceLibraryStore(root).ListAsync("Game", token)).Single(item => item.Scope == "Game");
                Program.Check(reloaded.Name == "Renamed picture" && reloaded.Directory == renamed.Directory, "Renamed resource survives a new library instance");
                await ExpectAsync<ArgumentException>(() => library.RenameAsync(renamed, "../escape", token));

                await ExpectAsync<ArgumentException>(() => library.RenameAsync(renamed, "CON", token));

                await ExpectAsync<OperationCanceledException>(() => library.RenameAsync(renamed, "Canceled rename", canceled.Token));
                var occupied = await library.SaveAsync(bundle, "Occupied", "Game", token);
                await ExpectAsync<IOException>(() => library.RenameAsync(renamed, "occupied", token));
                Program.Check(File.Exists(renamed.Files[0].Path) && File.Exists(occupied.Files[0].Path), "Rejected and canceled renames preserve both resources");
                using (var locked = new FileStream(renamed.Files[0].Path, FileMode.Open, FileAccess.Read, FileShare.None))
                    await ExpectAsync<IOException>(() => library.DeleteAsync(renamed, token));
                Program.Check(File.Exists(renamed.Files[0].Path) && File.Exists(Path.Combine(renamed.Directory, ".resource.json")), "Delete preflight rejects an in-use file before removing any resource contents");
                await ExpectAsync<OperationCanceledException>(() => library.DeleteAsync(renamed, canceled.Token));

                await library.DeleteAsync(renamed, token);

                await library.DeleteAsync(occupied, token);
                var globalRenamed = await library.RenameAsync(global, "Global renamed", token);
                await library.DeleteAsync(globalRenamed, token);
                Program.Check((await library.ListAsync("Game", token)).Count == 0, "Local and global resource deletion is durable");
                Program.Check(File.ReadAllText(Path.Combine(root, "games", "Game", "game.html")) == "Unchanged game", "Rename and delete never change the current game");

                await library.DiscardAsync(id);
                Program.Check(Directory.Exists(bundle.Directory) == false && Directory.Exists(renamed.Directory) == false, "Discarding staging after management removes only its owned temporary bundle");
                var orphan = Path.Combine(root, "temp", "resource-staging", "resource-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(orphan);
                File.WriteAllText(Path.Combine(orphan, "old.txt"), "old");
                Directory.SetLastWriteTimeUtc(orphan, DateTime.UtcNow.AddDays(-2));
                var stages = Enumerable.Range(0, 4).Select(_ => "resource-" + Guid.NewGuid().ToString("N")).ToArray();
                foreach (var stage in stages)
                    await library.CreateStagingAsync(stage, token);
                Program.Check(Directory.Exists(orphan) == false, "Old unowned staging is removed during bounded cleanup");

                await ExpectAsync<IOException>(() => library.CreateStagingAsync("resource-" + Guid.NewGuid().ToString("N"), token));
                foreach (var stage in stages)
                    await library.DiscardAsync(stage);
                Program.Check(ResourceLibraryStore.SuggestName("CON") == "Resource", "Reserved suggested resource names get a safe fallback");
                await FullBundleAsync(library, token);
            }
            finally
            {
                if (Path.GetFullPath(root).StartsWith(temporary + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == false
                    || Path.GetFileName(root).StartsWith("GameStudio-resource-test-", StringComparison.Ordinal) == false)
                    throw new InvalidOperationException(
                        "Resource test cleanup escaped its owned temporary directory.");
                Directory.Delete(root, true);
            }
        }

        private static async Task FullBundleAsync(ResourceLibraryStore library, CancellationToken token)
        {
            var id = "resource-" + Guid.NewGuid().ToString("N");
            await library.CreateStagingAsync(id, token);
            var body = "NAME: Full bundle\nDESCRIPTION: Metadata does not count as payload\nPAYLOAD: DOWNLOAD\n";
            foreach (var number in Enumerable.Range(0, 16))
            {
                var name = "file-" + number + ".txt";
                File.WriteAllText(library.StagedFile(id, name), "Payload");
                body += "FILE: " + name + "\nURL: https://example.invalid/" + name + "\n";
            }
            var bundle = await library.CompleteAsync(id, ResourceResponse.Parse(body), "Fixture", token);
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a7x8AAAAASUVORK5CYII=");

            await new ResourcePreviewStore(bundle).SaveAsync(png, png, token);
            var saved = await library.SaveAsync(bundle, "Full bundle", null, token);

            await library.DeleteAsync(saved, token);

            await library.DiscardAsync(id);
            Program.Check(Directory.Exists(saved.Directory) == false, "A maximum-size 16-file resource and both preview images delete successfully");
        }

        private static async Task ExpectAsync<T>(Func<Task> action) where T : Exception
        {
            try { await action(); }
            catch (T) { return; }

            throw new InvalidOperationException(
                "Expected " + typeof(T).Name);
        }
    }
}
