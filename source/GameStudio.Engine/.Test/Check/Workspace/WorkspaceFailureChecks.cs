using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class WorkspaceFailureChecks
    {
        internal static async Task RunAsync()
        {
            await CreationFailuresAsync();

            await CreationCancellationAsync();

            await RenameFailuresAsync();

            await BlockedCloseAsync(false);

            await BlockedCloseAsync(true);

            await LinksAsync();

            await FullValidationAsync();

            await RealGamesAsync();
        }

        private static async Task CreationFailuresAsync()
        {
            for (var scenario = 0; scenario < 8; scenario++)
            {
                using var fixture = new WorkspaceFixture();

                var faults = new FaultWorkspaceStorage(fixture.Root)
                {
                    FailCreateBefore = scenario == 0,
                    FailCreateAfter = scenario == 1 || scenario == 2 || scenario == 7,
                    AddUnexpectedStagingFile = scenario == 2,
                    ChangeStagedGame = scenario == 7,
                    FailMoveBefore = scenario == 3
                        ? 1
                        : 0,
                    FailMoveAfter = scenario == 4 || scenario == 6
                        ? 1
                        : 0,
                    FailRelease = scenario == 5,
                    FailListAfterMove = scenario == 6
                };

                var workspace = new ProjectWorkspace(faults, new EngineIdentitySource());
                var failure = await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() => workspace.CreateAsync("Created", fixture.Game));

                var expected = scenario == 4 || scenario == 5
                    ? MutationOutcomeEnum.CommittedWithWarning
                    : scenario == 2 || scenario == 6 || scenario == 7
                        ? MutationOutcomeEnum.RecoveryRequired
                        : MutationOutcomeEnum.NotApplied;

                Program.Check(failure.Result.Outcome == expected, "Create failure distinguishes pre-publication, retained recovery and confirmed publication: " + scenario);
                var catalog = await fixture.Workspace.ListAsync();

                if (scenario == 4 || scenario == 5)
                {
                    Program.Check(catalog.Projects.Single().Name == "Created", "A successful move remains a created project despite acknowledgement/release failure");
                    WorkspaceFixture.CheckFork(Path.Combine(fixture.Root, "games", "Created"), fixture.Game);
                }
                else if (scenario == 2)
                {
                    Program.Check(catalog.Projects.Count == 0 && catalog.OtherEntries.Single().Kind == WorkspaceEntryKindEnum.Staging, "Unexpected staging data remains hidden from the project menu and is reported");
                    Program.Check(await File.ReadAllTextAsync(Path.Combine(fixture.Root, "games", faults.LastStaging!, "unexpected.txt")) == "retain me", "Owned cleanup never deletes unfamiliar staging data");
                    Program.Check(failure.Result.RecoveryNames.Contains(faults.LastStaging!), "Failed staging cleanup identifies its retained recovery name");
                }
                else if (scenario == 6)
                {
                    Program.Check(failure.Result.RecoveryLocationsVerified == false && catalog.Projects.Single().Name == "Created", "Failed location reads report uncertainty without deleting a possibly committed project");
                }
                else if (scenario == 7)
                {
                    Program.Check(catalog.Projects.Count == 0 && catalog.OtherEntries.Single().Kind == WorkspaceEntryKindEnum.Staging,
                        "Modified staging content stays separate from committed projects");
                    Program.Check((await File.ReadAllTextAsync(Path.Combine(fixture.Root, "games", faults.LastStaging!, "game.html")))
                        .EndsWith("<!-- changed staging content -->", StringComparison.Ordinal), "Cleanup never deletes game bytes changed by another writer");
                }
                else
                {
                    Program.Check(catalog.Projects.Count == 0 && catalog.OtherEntries.Count == 0, "Failed owned creation cleans only its own staging layout");
                }

                // A failed release wrapper has already drained its real lock; a fresh operation still works.
                await fixture.Workspace.CreateAsync("Next", fixture.Game);
            }
        }

        private static async Task CreationCancellationAsync()
        {
            using var fixture = new WorkspaceFixture();
            using var cancel = new CancellationTokenSource();
            var faults = new FaultWorkspaceStorage(fixture.Root) { CancelAfterCreate = cancel };
            var workspace = new ProjectWorkspace(faults, new EngineIdentitySource());

            await WorkspaceFixture.ExpectAsync<OperationCanceledException>(() => workspace.CreateAsync("Cancelled", fixture.Game, cancel.Token));

            Program.Check((await fixture.Workspace.ListAsync()).OtherEntries.Count == 0 && (await fixture.Workspace.ListAsync()).Projects.Count == 0, "Cancellation before final move removes only verified owned staging");
        }

        private static async Task RenameFailuresAsync()
        {
            for (var scenario = 0; scenario < 8; scenario++)
            {
                using var fixture = new WorkspaceFixture();
                await fixture.Workspace.CreateAsync("Original", fixture.Game);
                var folder = Path.Combine(fixture.Root, "games", "Original");
                Directory.CreateDirectory(Path.Combine(folder, "studio"));
                await File.WriteAllTextAsync(Path.Combine(folder, "studio", "prompts.xml"), "retain prompts");

                var faults = new FaultWorkspaceStorage(fixture.Root)
                {
                    FailMoveBefore = scenario == 0
                        ? 1
                        : scenario == 1 || scenario == 2 || scenario == 6
                            ? 2
                            : 0,
                    FailMoveAfter = scenario == 2 || scenario == 7
                        ? 1
                        : scenario == 3
                            ? 2
                            : scenario == 4
                                ? 1
                                : scenario == 6
                                    ? 3
                                    : 0,
                    FailRelease = scenario == 5,
                    FailListAfterMove = scenario == 7
                };

                var initial = await fixture.Storage.ReadGameAsync("Original");
                var workspace = new ProjectWorkspace(faults, new EngineIdentitySource());

                var destination = scenario == 4 || scenario == 5
                    ? "Different"
                    : "original";

                var failure = await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() => workspace.RenameAsync("Original", destination));

                var expected = scenario == 3 || scenario == 4 || scenario == 5
                    ? MutationOutcomeEnum.CommittedWithWarning
                    : scenario == 2 || scenario == 7
                        ? MutationOutcomeEnum.RecoveryRequired
                        : MutationOutcomeEnum.NotApplied;

                Program.Check(failure.Result.Outcome == expected, "Rename failure distinguishes no move, rollback, uncertain recovery and committed warning: " + scenario);
                var catalog = await fixture.Workspace.ListAsync();

                var retained = scenario == 3 || scenario == 4 || scenario == 5
                    ? destination
                    : scenario == 2 || scenario == 7
                        ? catalog.OtherEntries.Single().Name
                        : "Original";

                Program.Check(await File.ReadAllTextAsync(Path.Combine(fixture.Root, "games", retained, "studio", "prompts.xml")) == "retain prompts", "Rename/rollback failure retains the whole project at its actual surviving location");
                Program.Check((await fixture.Storage.ReadGameAsync(retained))!.SequenceEqual(initial!), "Rename recovery never rewrites or loses game bytes");

                if (scenario == 2 || scenario == 7)
                {
                    Program.Check(catalog.Projects.Count == 0 && catalog.OtherEntries.Single().Kind == WorkspaceEntryKindEnum.Staging,
                        "Failed rollback retains a hidden recovery folder instead of pretending to restore the source");
                    Program.Check(failure.Result.RecoveryNames.Contains(retained), "Failed rollback reports the intact staging name");
                    Program.Check(failure.Result.RecoveryLocationsVerified == (scenario == 2), "Recovery result distinguishes verified locations from possible names");
                }
                else
                {
                    Program.Check(catalog.Projects.Single().Name == retained && catalog.OtherEntries.Count == 0, "Successful rename/rollback leaves exactly its intended project name");
                }

                await fixture.Workspace.CreateAsync("Next", fixture.Game);
            }
        }

        private static async Task BlockedCloseAsync(bool privateSave)
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("Open", fixture.Game);
            var memory = new MemoryProjectStorage();
            memory.Seed("game.html", Encoding.UTF8.GetString(fixture.Game));

            var blockedPath = privateSave
                ? "user/slot-1.json"
                : "game.html";

            var blocked = new BlockingStorage(memory, blockedPath);
            var faults = new FaultWorkspaceStorage(fixture.Root) { ProjectOverride = blocked };
            var workspace = new ProjectWorkspace(faults, new EngineIdentitySource());
            var opened = await workspace.OpenAsync("Open");

            Task write = privateSave
                ? TestUserPlanner.Create(opened.Storage).WriteAsync("user", "slot-1", "{\"v\":7}", null)
                : opened.Session.ApplyAsync("diff-workspace-drain", "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n");

            try
            {
                await blocked.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var watch = Stopwatch.StartNew();
                var closing = opened.CloseAsync();

                Program.Check(watch.Elapsed < TimeSpan.FromSeconds(1) && closing.IsCompleted == false, "Workspace close is asynchronous and retains its admitted blocked write");
                Program.Expect<ObjectDisposedException>(() => opened.Storage.AcquireMutationAsync());
                await WorkspaceFixture.ExpectAsync<WorkspaceProjectInUseException>(() => fixture.Workspace.RenameAsync("Open", "Closed"));
                blocked.Resume.TrySetResult(true);

                await write.WaitAsync(TimeSpan.FromSeconds(10));

                await closing.WaitAsync(TimeSpan.FromSeconds(10));

                Program.Check(privateSave == false || memory.Text("user/slot-1.json")!.Contains("7"), "Private save can finish its verification reads during close");
                Program.Expect<ObjectDisposedException>(() => opened.Storage.ReadAsync("game.html"));
                await fixture.Workspace.RenameAsync("Open", "Closed");

                Program.Check((await fixture.Workspace.ListAsync()).Projects.Single().Name == "Closed", "Close releases lifetime admission only after all admitted work drains");
            }
            finally
            {
                blocked.Resume.TrySetResult(true);

                await write;

                await opened.CloseAsync();
            }
        }

        private static async Task LinksAsync()
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("Real", fixture.Game);
            var link = Path.Combine(fixture.Root, "games", "Linked");
            Directory.CreateSymbolicLink(link, Path.Combine(fixture.Root, "games", "Real"));

            try
            {
                var catalog = await fixture.Workspace.ListAsync();

                Program.Check(catalog.Projects.Single().Name == "Real" && catalog.OtherEntries.Single().Kind == WorkspaceEntryKindEnum.ReparsePoint, "Workspace catalog never follows a linked project directory");
                await WorkspaceFixture.ExpectAsync<DirectoryNotFoundException>(() => fixture.Workspace.OpenAsync("Linked"));

                await WorkspaceFixture.ExpectAsync<IOException>(() => fixture.Workspace.CreateAsync("Linked", fixture.Game));

                await WorkspaceFixture.ExpectAsync<UnauthorizedAccessException>(() => new FileWorkspaceStorage(link).ListAsync());
            }
            finally
            {
                Directory.Delete(link);
            }
        }

        private static async Task FullValidationAsync()
        {
            using var fixture = new WorkspaceFixture();
            var text = Encoding.UTF8.GetString(fixture.Game);
            var container = ContainerCodec.Read(text);
            var catalog = System.Text.Json.Nodes.JsonNode.Parse(container.CatalogJson)!;
            var entry = catalog["entries"]!.AsArray().Single(item => item!["path"]!.GetValue<string>() == "host/main.js")!;
            entry["lines"] = new System.Text.Json.Nodes.JsonArray("const broken = ;");

            var start = text.IndexOf("<script type=\"application/json\" id=\"gamestudio-bundle\">", StringComparison.Ordinal)
                + "<script type=\"application/json\" id=\"gamestudio-bundle\">".Length;

            var end = text.IndexOf("</script>", start, StringComparison.Ordinal);
            var bytes = Encoding.UTF8.GetBytes(text.Substring(0, start) + catalog.ToJsonString() + text.Substring(end));

            Program.Check(ContainerCodec.Read(Encoding.UTF8.GetString(bytes)).Resources.Count == container.Resources.Count, "Malformed-module fixture still has a structurally valid source inventory");
            await WorkspaceFixture.ExpectAsync<PatchRejectedException>(() => fixture.Workspace.CreateAsync("BadModule", bytes));

            Program.Check((await fixture.Workspace.ListAsync()).Projects.Count == 0, "Full module validation rejects a bad starter before creation");
            await fixture.Workspace.CreateAsync("BadOnOpen", fixture.Game);

            await File.WriteAllBytesAsync(Path.Combine(fixture.Root, "games", "BadOnOpen", "game.html"), bytes);

            await WorkspaceFixture.ExpectAsync<PatchRejectedException>(() => fixture.Workspace.OpenAsync("BadOnOpen"));
        }

        private static async Task RealGamesAsync()
        {
            using var fixture = new WorkspaceFixture();
            var folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Games");

            foreach (var file in Directory.GetFiles(folder, "*.html"))
            {
                var bytes = await File.ReadAllBytesAsync(file);
                var name = Path.GetFileNameWithoutExtension(file);
                var created = await fixture.Workspace.CreateAsync(name, bytes);
                var opened = await fixture.Workspace.OpenAsync(name);

                try
                {
                    var source = await opened.Session.CaptureSourceAsync();

                    WorkspaceFixture.CheckFork(Path.Combine(fixture.Root, "games", name), bytes);
                    Program.Check(ContentIdentity.Hash(source.CopyHtml()) == created.SourceHash && opened.InitialSourceHash == created.SourceHash,
                        "Workspace create/open reports the new standalone game hash: " + name);
                    Program.Check((await opened.Session.ReadHistoryAsync()).Count == 0, "A new project never invents a source game's prior history: " + name);
                }
                finally
                {
                    await opened.CloseAsync();
                }
            }
        }
    }
}
