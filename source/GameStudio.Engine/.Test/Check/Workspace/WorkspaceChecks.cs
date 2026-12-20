using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class WorkspaceChecks
    {
        internal static async Task RunAsync()
        {
            Names();

            await CreationAndOpenAsync();

            await RenameAsync();

            await ConcurrentCreateAsync();

            await BadGameAndOpenCleanupAsync();

            await LeaseCancellationAsync();

            await StaleHandlesAsync();
        }

        private static void Names()
        {
            foreach (var name in new[] { "", ".", "..", "../escape", "A/B", "A\\B", "CON", "con.txt", "LPT1", "COM¹", "LPT³.txt",
                "name.", "name ", " space", "bad:name", "A?B", "A\0B", "a\nb", "a<b", "a|b", ".none", ".new-game-test", ".RENAME-test", new string('a', 81) })
                Program.Expect<ArgumentException>(() => ProjectNamePolicy.Validate(name));

            foreach (var name in new[] { "Willowmere", "My Game", "Ocean & Sky", "夏の森", "Café", new string('x', 80) })
            {
                ProjectNamePolicy.Validate(name);
                Program.Check(true, "Portable game name is retained: " + name);
            }

            Program.Expect<ArgumentNullException>(() => ProjectNamePolicy.Validate(null!));
            Program.Expect<ArgumentNullException>(() => new ProjectWorkspace((string)null!));
            Program.Expect<ArgumentNullException>(() => new ProjectWorkspace(null!, new EngineIdentitySource()));
        }

        private static async Task CreationAndOpenAsync()
        {
            using var fixture = new WorkspaceFixture();

            Program.Check((await fixture.Workspace.ListAsync()).Projects.Count == 0, "Workspace needs no shell/browser to show an empty project catalog");
            var borrowed = fixture.Game.ToArray();
            var creation = fixture.Workspace.CreateAsync("Alpha", borrowed);
            borrowed[0] = 0;
            var created = await creation;

            var path = Path.Combine(fixture.Root, "games", "Alpha");

            WorkspaceFixture.CheckFork(path, fixture.Game);
            var initial = await File.ReadAllBytesAsync(Path.Combine(path, "game.html"));
            Program.Check(created.Outcome == MutationOutcomeEnum.Committed && created.SourceHash == ContentIdentity.Hash(initial),
                "Creation reports the committed game hash");
            Program.Check(Directory.Exists(Path.Combine(path, "diffs")) == false, "Creation does not add obsolete disk-inbox folders");
            await WorkspaceFixture.ExpectAsync<IOException>(() => fixture.Workspace.CreateAsync("alpha", fixture.Game));

            var projects = Path.Combine(fixture.Root, "games");
            Directory.CreateDirectory(Path.Combine(projects, ".new-game-interrupted"));
            Directory.CreateDirectory(Path.Combine(projects, ".rename-interrupted"));
            await File.WriteAllBytesAsync(Path.Combine(projects, ".new-game-interrupted", "game.html"), fixture.Game);

            await File.WriteAllBytesAsync(Path.Combine(projects, ".rename-interrupted", "game.html"), fixture.Game);

            await File.WriteAllTextAsync(Path.Combine(projects, "occupied"), "file collision");
            var catalog = await fixture.Workspace.ListAsync();

            Program.Check(catalog.Projects.Single().Name == "Alpha" && catalog.Projects.Single().GameBytes == initial.Length, "Metadata listing exposes only committed projects");
            Program.Check(catalog.OtherEntries.Count(entry => entry.Kind == WorkspaceEntryKindEnum.Staging) == 2, "Interrupted creation and rename folders are reported outside the project menu");
            await WorkspaceFixture.ExpectAsync<IOException>(() => fixture.Workspace.CreateAsync("Occupied", fixture.Game));
            var opened = await fixture.Workspace.OpenAsync("aLpHa");

            try
            {
                Program.Check(opened.Name == "Alpha" && opened.InitialSourceHash == created.SourceHash, "Open resolves actual casing and validates the original game");
                var other = await new ProjectWorkspace(fixture.Root).OpenAsync("Alpha");

                try
                {
                    await WorkspaceFixture.ExpectAsync<WorkspaceProjectInUseException>(() => fixture.Workspace.RenameAsync("Alpha", "Beta"));
                }
                finally
                {
                    await other.CloseAsync();
                }

                var records = TestUserPlanner.Create(opened.Storage);
                await records.WriteAsync("user", "slot-1", "{\"level\":4}", null);

                await opened.Session.ApplyAsync("diff-workspace", "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n");
                Program.Check((await opened.Session.ReadHistoryAsync()).Count == 1 && (await records.ReadAsync("user", "slot-1"))!.PayloadJson == "{\"level\":4}", "Opened session supports independent source/history and private records");
            }
            finally
            {
                await opened.CloseAsync();
            }

            Program.Expect<ObjectDisposedException>(() => opened.Storage.ReadAsync("game.html"));
            Program.Expect<ObjectDisposedException>(() => opened.Storage.AcquireMutationAsync());
            Program.Expect<ObjectDisposedException>(() => opened.Session.StartActivity());
        }

        private static async Task RenameAsync()
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("Original", fixture.Game);
            var folder = Path.Combine(fixture.Root, "games", "Original");
            Directory.CreateDirectory(Path.Combine(folder, "user"));
            await File.WriteAllBytesAsync(Path.Combine(folder, "user", "slot-1.json"), new byte[] { 0, 1, 2, 255 });

            using (var session = await fixture.Workspace.OpenAsync("Original"))
            {
                await session.Session.ApplyAsync("diff-rename", "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n");

                await session.CloseAsync();
            }

            var committed = await File.ReadAllBytesAsync(Path.Combine(folder, "game.html"));
            var history = await File.ReadAllBytesAsync(Path.Combine(folder, "state/applied", "diff-rename.xml"));

            Directory.CreateDirectory(Path.Combine(folder, "studio"));
            await File.WriteAllTextAsync(Path.Combine(folder, "studio", "prompts.xml"), "private prompts");

            await File.WriteAllTextAsync(Path.Combine(folder, "studio", "studio-state.xml"), "native metadata");

            await WorkspaceFixture.ExpectAsync<IOException>(() => fixture.Workspace.RenameAsync("Original", "Renamed", new string('0', 64)));
            Program.Expect<ArgumentException>(() => fixture.Workspace.RenameAsync("Original", "Renamed", "0" + new string('z', 63)));
            var result = await fixture.Workspace.RenameAsync("Original", "Renamed", ContentIdentity.Hash(committed));

            Program.Check(result.Outcome == MutationOutcomeEnum.Committed && Directory.Exists(folder) == false, "Rename publishes the whole project without changing game bytes");
            folder = Path.Combine(fixture.Root, "games", "Renamed");

            Program.Check((await File.ReadAllBytesAsync(Path.Combine(folder, "game.html"))).SequenceEqual(committed), "Rename preserves exact HTML and container UID");
            Program.Check((await File.ReadAllBytesAsync(Path.Combine(folder, "user", "slot-1.json"))).SequenceEqual(new byte[] { 0, 1, 2, 255 }), "Rename preserves private bytes");
            Program.Check((await File.ReadAllBytesAsync(Path.Combine(folder, "state/applied", "diff-rename.xml"))).SequenceEqual(history)
                && await File.ReadAllTextAsync(Path.Combine(folder, "studio", "prompts.xml")) == "private prompts"
                && await File.ReadAllTextAsync(Path.Combine(folder, "studio", "studio-state.xml")) == "native metadata", "Rename preserves journals, prompts and metadata without interpreting them");
            await fixture.Workspace.RenameAsync("Renamed", "renamed");

            Program.Check((await fixture.Workspace.ListAsync()).Projects.Single().Name == "renamed", "Case-only rename preserves exact requested spelling");
            Program.Check((await fixture.Workspace.RenameAsync("renamed", "renamed")).Outcome == MutationOutcomeEnum.Unchanged, "Exact-name rename is an explicit no-op");
            await fixture.Workspace.CreateAsync("Other", fixture.Game);

            await WorkspaceFixture.ExpectAsync<IOException>(() => fixture.Workspace.RenameAsync("renamed", "OTHER"));
            var fresh = await fixture.Workspace.OpenAsync("renamed");

            await fresh.CloseAsync();

            Program.Check(fresh.InitialSourceHash == ContentIdentity.Hash(committed), "Renamed project reopens as a fresh pinned session");
        }

        private static async Task ConcurrentCreateAsync()
        {
            using var fixture = new WorkspaceFixture();
            var other = new ProjectWorkspace(fixture.Root);
            var first = fixture.Workspace.CreateAsync("Race", fixture.Game);
            var second = other.CreateAsync("race", fixture.Game);

            try
            {
                await Task.WhenAll(first, second);
            }
            catch (IOException)
            {
                Program.Check(first.IsCompletedSuccessfully != second.IsCompletedSuccessfully, "Separate workspace instances admit exactly one case-insensitive creation");
            }

            Program.Check((await fixture.Workspace.ListAsync()).Projects.Count == 1, "Concurrent creation never leaves two visible projects or overwrites one");
        }

        private static async Task BadGameAndOpenCleanupAsync()
        {
            using var fixture = new WorkspaceFixture();
            var invalid = Encoding.UTF8.GetBytes("<!doctype html><p>not a game container</p>");

            await WorkspaceFixture.ExpectAsync<InvalidDataException>(() => fixture.Workspace.CreateAsync("Invalid", invalid));

            Program.Check(Directory.Exists(Path.Combine(fixture.Root, "games")) == false, "Malformed starter fails before any project/staging publication");
            await fixture.Workspace.CreateAsync("Valid", fixture.Game);
            var faults = new FaultWorkspaceStorage(fixture.Root) { ChangeOnSecondRead = true };
            var workspace = new ProjectWorkspace(faults, new EngineIdentitySource());

            await WorkspaceFixture.ExpectAsync<IOException>(() => workspace.OpenAsync("Valid"));

            var releaseFault = new FaultWorkspaceStorage(fixture.Root) { FailRelease = true };
            var releaseError = await WorkspaceFixture.ExpectAsync<IOException>(() => new ProjectWorkspace(releaseFault, new EngineIdentitySource()).OpenAsync("Valid"));

            Program.Check(releaseError.Message.Contains("Injected release failure"), "Open reports the actual release failure rather than an unrelated missing-project error");
            var combinedFault = new FaultWorkspaceStorage(fixture.Root) { FailRelease = true, ChangeOnSecondRead = true };
            var combined = await WorkspaceFixture.ExpectAsync<AggregateException>(() => new ProjectWorkspace(combinedFault, new EngineIdentitySource()).OpenAsync("Valid"));

            Program.Check(combined.Flatten().InnerExceptions.Any(error => error.Message.Contains("changed while opening"))
                && combined.Flatten().InnerExceptions.Any(error => error.Message.Contains("Injected release failure")), "Open cleanup preserves both the primary failure and release failure");

            await fixture.Workspace.RenameAsync("Valid", "ReleasedAfterOpenFailure");

            Program.Check((await fixture.Workspace.ListAsync()).Projects.Any(entry => entry.Name == "ReleasedAfterOpenFailure"), "Open release failure closes its prepared session before returning an error");

            await fixture.Workspace.RenameAsync("ReleasedAfterOpenFailure", "AfterFailedOpen");

            Program.Check((await fixture.Workspace.ListAsync()).Projects.Single().Name == "AfterFailedOpen", "Failed opening drains the partial session and releases its project/workspace leases");
            var file = Path.Combine(fixture.Root, "games", "AfterFailedOpen", "game.html");
            await File.WriteAllBytesAsync(file, invalid);

            Program.Check((await fixture.Workspace.ListAsync()).Projects.Count == 1, "Catalog metadata does not parse every game");
            await WorkspaceFixture.ExpectAsync<InvalidDataException>(() => fixture.Workspace.OpenAsync("AfterFailedOpen"));
        }

        private static async Task StaleHandlesAsync()
        {
            using var fixture = new WorkspaceFixture();
            var first = await fixture.Workspace.CreateAsync("Original", fixture.Game);
            var old = await fixture.Workspace.OpenAsync("Original");
            var pending = await old.Session.PreparePatchAsync("diff-stale-workspace", "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n");

            await old.CloseAsync();

            await fixture.Workspace.RenameAsync("Original", "Moved");

            var second = await fixture.Workspace.CreateAsync("Original", fixture.Game);

            Program.Expect<ObjectDisposedException>(() => pending.CommitAsync());
            await WorkspaceFixture.ExpectAsync<ObjectDisposedException>(() => TestUserPlanner.Create(old.Storage).WriteAsync("user", "slot-1", "true", null));

            Program.Check(first.SourceHash != second.SourceHash
                && ContentIdentity.Hash((await fixture.Storage.ReadGameAsync("Original"))!) == second.SourceHash
                && ContentIdentity.Hash((await fixture.Storage.ReadGameAsync("Moved"))!) == first.SourceHash, "Stale handles cannot target a recreated name");
            var faults = new FaultWorkspaceStorage(fixture.Root) { AmbiguousCatalog = true };
            await fixture.Workspace.CreateAsync("Valid", fixture.Game);
            var workspace = new ProjectWorkspace(faults, new EngineIdentitySource());
            var catalog = await workspace.ListAsync();

            Program.Check(catalog.Projects.All(entry => entry.Name != "Valid")
                && catalog.OtherEntries.Count(entry => entry.Kind == WorkspaceEntryKindEnum.AmbiguousName) == 2, "Case-colliding projects are diagnosed instead of presented as safe menu choices");
            await WorkspaceFixture.ExpectAsync<IOException>(() => workspace.OpenAsync("Valid"));
        }

        private static async Task LeaseCancellationAsync()
        {
            using var fixture = new WorkspaceFixture();
            var lease = await fixture.Storage.AcquireMutationAsync();
            using var cancel = new CancellationTokenSource(100);

            try
            {
                await WorkspaceFixture.ExpectAsync<OperationCanceledException>(() => new ProjectWorkspace(fixture.Root).CreateAsync("Cancelled", fixture.Game, cancel.Token));
            }
            finally
            {
                lease.Dispose();

                await lease.Completion;
            }

            Program.Check((await fixture.Workspace.ListAsync()).Projects.Count == 0, "Cancelled workspace contention never publishes a project");
        }
    }
}
