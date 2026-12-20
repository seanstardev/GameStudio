using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class CreationChecks
    {
        private static async Task CheckImportsAsync(WorkspaceFixture fixture)
        {
            var published = ContainerCodec.Publish(fixture.Game);
            Program.Check(GameArchive.Pack(fixture.Game).Length != fixture.Game.Length &&
                GameArchive.Pack(published).SequenceEqual(published), "Import covers editable and compressed inputs");
            var ids = new System.Collections.Generic.HashSet<string>();
            foreach (var (name, input) in new[] { ("Working", fixture.Game), ("Published", published) })
            {
                var original = input.ToArray();

                var game = PublishedGameImport.Inspect(name + ".html", input, default)
                    ?? throw new InvalidDataException("Studio game was routed to prototype import.");

                await game.CreateAsync(fixture.Root, name, default);

                var folder = Path.Combine(fixture.Root, "games", name);
                WorkspaceFixture.CheckFork(folder, fixture.Game);
                var bytes = File.ReadAllBytes(Path.Combine(folder, "game.html"));
                var baseline = File.ReadAllBytes(Path.Combine(folder, "state", "base.html"));
                Program.Check(original.SequenceEqual(input), "Import leaves the selected file unchanged");
                Program.Check(ids.Add(ContainerCodec.Read(Encoding.UTF8.GetString(bytes)).GameUid), "Each import has a unique identity");
                Program.Check(!baseline.SequenceEqual(bytes) && GameArchive.Expand(baseline).SequenceEqual(bytes),
                    "Imported game is editable with an exact archived baseline");
            }
        }

        internal static async Task RunAsync()
        {
            using var fixture = new WorkspaceFixture();
            await CheckImportsAsync(fixture);
            var creation = new ProjectCreationStore(fixture.Root);
            await creation.CreateAsync("Fresh", fixture.Game);
            var folder = Path.Combine(fixture.Root, "games", "Fresh");
            var storage = new FileProjectStorage(folder);
            var metadata = new StudioMetadataStore(storage);
            var checkpoints = new CheckpointStore(folder);
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jN1sAAAAASUVORK5CYII=");
            using (var session = await ProjectSession.OpenAsync(storage))
            {
                Program.Check((await metadata.ReadAsync()).Creation!.IsCreating(await session.ReadHistoryAsync()), "Fresh project starts in Create game");
                session.DataPlanner = TestUserPlanner.Instance;
                await session.WriteAuthoredAsync("layout", "{\"x\":1}", null);
                Program.Check((await metadata.ReadAsync()).Creation!.IsCreating(await session.ReadHistoryAsync()), "Data saves do not complete creation");
                await session.CloseAsync();
            }
            var first = checkpoints.Create("alpha", "Before creation", png, checkpoints.CaptureIdentity());
            using (var session = await ProjectSession.OpenAsync(storage))
            {
                Program.Check((await metadata.ReadAsync()).Creation!.IsCreating(await session.ReadHistoryAsync()), "An initial Data-only checkpoint remains Create game");
                using (await session.PreparePatchAsync("diff-prepared", "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n")) { }
                Program.Check((await metadata.ReadAsync()).Creation!.IsCreating(await session.ReadHistoryAsync()), "Preparing a valid update does not complete creation");
                await session.ApplyAsync("diff-created", "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n");
                var change = (await session.ReadHistoryAsync()).First().Name;
                Program.Check((await metadata.ReadAsync()).Creation!.IsCreating(await session.ReadHistoryAsync()) == false, "Applying an agent update switches to Change request");
                await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { change });
                Program.Check((await metadata.ReadAsync()).Creation!.IsCreating(await session.ReadHistoryAsync()), "Undoing the only agent update restores Create game");
                await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { change });
                Program.Check((await metadata.ReadAsync()).Creation!.IsCreating(await session.ReadHistoryAsync()) == false, "Redo switches back to Change request");
                await session.CloseAsync();
            }
            var second = checkpoints.Create("beta", "Created", png, checkpoints.CaptureIdentity());
            using (var session = await ProjectSession.OpenAsync(storage))
            {
                Program.Check((await session.ReadHistoryAsync()).Count == 0 && (await metadata.ReadAsync()).Creation!.IsCreating(await session.ReadHistoryAsync()) == false,
                    "A checkpoint history reset and restart do not return a created game to Create game");
                await session.CloseAsync();
            }
            checkpoints.Restore(second.Folder);
            using (var session = await ProjectSession.OpenAsync(storage))
            {
                Program.Check((await metadata.ReadAsync()).Creation!.IsCreating(await session.ReadHistoryAsync()) == false, "Restoring a created checkpoint retains Change request");
                await session.CloseAsync();
            }
            checkpoints.Restore(first.Folder);
            using (var session = await ProjectSession.OpenAsync(storage))
            {
                Program.Check((await metadata.ReadAsync()).Creation!.IsCreating(await session.ReadHistoryAsync()), "Restoring the pre-creation checkpoint returns Create game");
                await session.CloseAsync();
            }

            var library = new ResourceLibraryStore(fixture.Root);
            var html = Encoding.UTF8.GetBytes("<!doctype html><title>Prototype</title><canvas></canvas>");
            var imported = await library.ImportHtmlAsync("prototype.html", html);
            var global = await library.SaveAsync(imported, "Prototype", null, CancellationToken.None);
            await creation.CreateAsync("From resource", fixture.Game, global);

            await creation.CreateAsync("From import", fixture.Game, imported);
            var local = (await library.ListAsync("From resource", CancellationToken.None)).Single(bundle => bundle.Scope == "From resource");
            Program.Check(local.IsStartingPoint && local.Id != global.Id && File.ReadAllBytes(local.Files.Single().Path).SequenceEqual(html),
                "Resource creation publishes an independent protected local prototype with a fresh ID");
            var importedContext = await new StudioMetadataStore(new FileProjectStorage(Path.Combine(fixture.Root, "games", "From import"))).ReadAsync();
            Program.Check(importedContext.Creation!.Origin == "import", "Imported HTML retains its creation origin");
            await WorkspaceFixture.ExpectAsync<InvalidOperationException>(() => library.DeleteAsync(local));
            var renamed = await library.RenameAsync(local, "Original prototype");
            Program.Check(renamed.IsStartingPoint && renamed.Id == local.Id, "Renaming the starting point preserves its role and binding");
            await WorkspaceFixture.ExpectAsync<InvalidOperationException>(() => library.DeleteAsync(renamed));

            await library.DeleteAsync(global);
            Program.Check(File.Exists(renamed.Files.Single().Path), "Deleting the global original leaves the local starting point intact");
            var copies = new ProjectCopyStore(fixture.Root);
            var selected = await copies.InspectAsync("From resource");
            await copies.CreateAsync(new ProjectCopyRequestDto(selected, "Existing copy", false));
            var copied = await new StudioMetadataStore(new FileProjectStorage(Path.Combine(fixture.Root, "games", "Existing copy"))).ReadAsync();
            Program.Check(copied.Creation == null, "Copying an existing game starts with normal Change request semantics");
            await WorkspaceFixture.ExpectAsync<IOException>(() => creation.CreateAsync("Fresh", fixture.Game));
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await WorkspaceFixture.ExpectAsync<OperationCanceledException>(() => creation.CreateAsync("Canceled", fixture.Game, cancellation: cancellation.Token));
            Program.Check(Directory.GetDirectories(Path.Combine(fixture.Root, "games"), ".new-game-*").Length == 0,
                "Collision and cancellation leave no partial new-game staging folders");
            var sourceFile = imported.Files.Single().Path;

            var failure = await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() =>
                creation.CreateAsync("Changed prototype", fixture.Game, imported, new ProgressProbe(phase =>
                {
                    if (phase == "Copying resources…")
                        File.WriteAllText(sourceFile, "changed after planning");
                })));

            Program.Check(failure.Result.Outcome == MutationOutcomeEnum.NotApplied
                && Directory.Exists(Path.Combine(fixture.Root, "games", "Changed prototype")) == false
                && Directory.GetDirectories(Path.Combine(fixture.Root, "games"), ".new-game-*").Length == 0,
                "Prototype changes after planning abort publication and clean the owned generated metadata");
            File.WriteAllBytes(sourceFile, html);
            await library.DiscardAsync(imported.Id);
        }

        private sealed class ProgressProbe : IProgress<string>
        {
            private readonly Action<string> _report;

            internal ProgressProbe(Action<string> report)
            {
                _report = report
                    ?? throw new ArgumentNullException(nameof(report));
            }

            public void Report(string phase)
                => _report(phase);
        }
    }
}
