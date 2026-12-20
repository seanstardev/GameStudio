using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class CheckpointRecoveryChecks
    {
        private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jN1sAAAAASUVORK5CYII=");
        private const string First = "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n";
        private const string Second = "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n";

        internal static async Task RunAsync()
        {
            using var seed = new WorkspaceFixture();
            await seed.Workspace.CreateAsync("Crash", seed.Game);
            var source = Path.Combine(seed.Root, "games/Crash");
            using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(source)))
                await session.CloseAsync();
            var store = new CheckpointStore(source);
            var first = store.Create("alpha", "Before edits", Png, store.CaptureIdentity());
            using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(source)))
            {
                await session.ApplyAsync("diff-a", First);

                await session.CloseAsync();
            }
            store.Create("beta", "After first edit", Png, store.CaptureIdentity());
            using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(source)))
            {
                await session.ApplyAsync("diff-b", Second);

                await session.CloseAsync();
            }
            Directory.CreateDirectory(Path.Combine(source, "studio"));
            File.WriteAllText(Path.Combine(source, "studio", "prompts.xml"), "keep me");
            var original = File.ReadAllBytes(Path.Combine(source, "game.html"));
            var total = 0;
            using (var probe = new WorkspaceFixture())
            {
                var path = Copy(source, probe);
                new CheckpointStore(path, _ => total++).Restore(first.Folder);
            }
            for (var stop = 1; stop <= total; stop++)
            {
                using var fixture = new WorkspaceFixture();
                var path = Copy(source, fixture);
                var count = 0;

                var failing = new CheckpointStore(path, _ =>
                {
                    if (++count == stop)
                        throw new IOException(
                            "Injected restore interruption");
                });

                try { failing.Restore(first.Folder); }
                catch (IOException) { }
                Program.Check(count == stop, "Measured restore durable boundary reached");
                var admitted = File.Exists(Path.Combine(path, ".checkpoint-operation/transaction.xml"));
                var recovered = new CheckpointStore(path);
                recovered.Recover();
                recovered.Recover();
                Program.Check(File.ReadAllBytes(Path.Combine(path, "game.html")).SequenceEqual(admitted
                    ? store.ReadGame(first.Folder)
                    : original),
                    "Restore recovery chooses the exact admitted or untouched game");
                Program.Check(recovered.List().Count == (admitted
                    ? 1
                    : 2), "Newer checkpoints disappear only after restore admission");
                Program.Check(File.ReadAllText(Path.Combine(path, "studio", "prompts.xml")) == "keep me", "Restore faults never replace excluded workspace files");
                Program.Check(Directory.Exists(Path.Combine(path, ".checkpoint-operation")) == false, "Restore recovery removes staging only after completion");
                using var session = await ProjectSession.OpenAsync(new FileProjectStorage(path));
                var rows = await session.ReadHistoryAsync();
                Program.Check(admitted
                    ? rows.Count == 0
                    : rows.Count == 1 && rows[0].State == HistoryStateEnum.Applied,
                    "Recovered restore history matches the saved applied chain or untouched live chain");
                await session.CloseAsync();
            }
            using (var fixture = new WorkspaceFixture())
            {
                var path = Copy(source, fixture);

                var failing = new CheckpointStore(path, file =>
                {
                    if (file == ".checkpoint-operation/transaction.xml")
                        throw new IOException(
                            "Intent published");
                });

                try { failing.Restore(first.Folder); }
                catch (IOException) { }
                File.AppendAllText(Path.Combine(path, "game.html"), "external change");
                var changed = File.ReadAllBytes(Path.Combine(path, "game.html"));
                Program.Expect<InvalidDataException>(() => new CheckpointStore(path).Recover());
                Program.Check(File.ReadAllBytes(Path.Combine(path, "game.html")).SequenceEqual(changed), "Recovery refuses unexpected external game bytes without overwriting them");
            }
            await ChangedCaptureSourceAsync();

            await RenameAsync();
        }

        private static async Task ChangedCaptureSourceAsync()
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("Capture guard", fixture.Game);
            var path = Path.Combine(fixture.Root, "games", "Capture guard");
            var game = Path.Combine(path, "game.html");

            var store = new CheckpointStore(path, file =>
            {
                if (file == ".checkpoint-operation/transaction.xml")
                {
                    File.AppendAllText(game, "<!-- external source change -->");
                    throw new IOException(
                        "Interrupted creation after an external source change");
                }
            });

            try { store.Create("alpha", "Source guard", Png, store.CaptureIdentity()); }
            catch (IOException) { }
            var changed = File.ReadAllBytes(game);
            Program.Expect<InvalidDataException>(() => new CheckpointStore(path).Recover());
            Program.Check(File.ReadAllBytes(game).SequenceEqual(changed), "Creation recovery preserves an unexpected external working game");
            Program.Check(Directory.Exists(Path.Combine(path, "checkpoint")) == false, "Creation source guard refuses before publishing snapshot files");
        }

        private static async Task RenameAsync()
        {
            using var fixture = new WorkspaceFixture();
            var name = "A game with spaces-and-a-hyphen " + new string('x', 40);
            await fixture.Workspace.CreateAsync(name, fixture.Game);
            var path = Path.Combine(fixture.Root, "games", name);
            using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(path)))
                await session.CloseAsync();
            var store = new CheckpointStore(path);
            var original = store.Create("alpha", "Original name", Png, store.CaptureIdentity());
            Program.Check(original.Folder.EndsWith(name, StringComparison.Ordinal), "Long accepted game names survive the checkpoint prefix unchanged");
            await fixture.Workspace.RenameAsync(name, "Changed Name");
            store = new CheckpointStore(Path.Combine(fixture.Root, "games/Changed Name"));
            await fixture.Workspace.CreateAsync(name, fixture.Game);
            Program.Expect<IOException>(() => store.Restore(original.Folder));
            Program.Check(Directory.Exists(Path.Combine(fixture.Root, "games/Changed Name")), "A captured-name collision refuses restore before moving the current project");
            await fixture.Workspace.RenameAsync(name, "Unrelated Project");
            var result = store.Restore(original.Folder);
            Program.Check(result == name && Directory.Exists(Path.Combine(fixture.Root, "games/Changed Name")) == false,
                "Restore reinstates the exact captured game and project-folder name");
        }

        private static string Copy(string source, WorkspaceFixture fixture)
        {
            var target = Path.Combine(fixture.Root, "games/Crash");
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(target, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
            }
            return target;
        }
    }
}
