using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class CheckpointChecks
    {
        private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jN1sAAAAASUVORK5CYII=");
        private const string First = "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n";
        private const string Second = "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n";

        internal static async Task RunAsync()
        {
            await EmbeddedNameChecks.RunAsync(Png);

            await CheckpointIntegrityChecks.RunAsync();

            using var fixture = new WorkspaceFixture();
            var project = await fixture.Workspace.CreateAsync("Checkpoint Game", fixture.Game);
            var folder = Path.Combine(fixture.Root, "games", "Checkpoint Game");
            var storage = new FileProjectStorage(folder);
            using (var session = await ProjectSession.OpenAsync(storage))
            {
                using (var activity = session.StartActivity())
                    Program.Expect<InvalidOperationException>(session.AssertCheckpointIdle);
                using (var prepared = await session.PreparePatchAsync("diff-check", First))
                {
                    Program.Expect<InvalidOperationException>(session.AssertCheckpointIdle);
                    prepared.Dispose();
                    await prepared.Completion;
                }
                session.AssertCheckpointIdle();
                await session.ApplyAsync("diff-before-first", First);

                await TestUserPlanner.Create(storage).WriteAsync("user", "slot-1", "{\"level\":4}", null);

                await session.CloseAsync();
            }
            var metadata = new StudioMetadataStore(storage);
            var binding = await metadata.GetBindingAsync("agent-a");
            await metadata.SaveLastAgentAsync("agent-a");

            await metadata.SaveIncludeScreenshotAsync(false);
            var receiptAtFirst = (await metadata.ReadAsync()).AppliedHashes.ToArray();
            var saved = File.ReadAllBytes(Path.Combine(folder, "game.html"));
            File.WriteAllText(Path.Combine(folder, "studio", "prompts.xml"), "private prompt material");
            var store = new CheckpointStore(folder);
            var originalBaseline = File.ReadAllBytes(Path.Combine(folder, "state/base.html"));
            var cp1 = store.Create("alpha", "First stable milestone", Png, store.CaptureIdentity());
            Program.Check(File.ReadAllBytes(Path.Combine(folder, "checkpoint", cp1.Folder, "state/base.html")).SequenceEqual(originalBaseline)
                && File.Exists(Path.Combine(folder, "checkpoint", cp1.Folder, "preceding-base.xml")) == false,
                "Checkpoint state/base.html preserves the exact original baseline without an obsolete companion");
            Program.Check(File.ReadAllText(Path.Combine(folder, "checkpoint", cp1.Folder, "checkpoint.xml"))
                .Replace("\r\n", "\n").Contains("\n  <"), "Checkpoint XML is structurally indented");
            Program.Check(cp1.Number == 1 && cp1.Folder == "1-checkpoint-alpha-Checkpoint Game", "Checkpoint name uses increasing number, tag and exact current name");
            Program.Check(cp1.HistoryCount == 1 && Directory.GetFiles(Path.Combine(folder, "state/applied"), "*.xml").Length == 0,
                "First checkpoint captures its applied history and starts live history empty");
            Program.Check(store.CanCreate() == false && store.ReadRecords(cp1.Folder).Any(record => record.Kind == "user" && record.PayloadJson.Contains("4")),
                "Identical state cannot create another checkpoint; saved user state is independently readable");
            using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(folder)))
            {
                await session.ApplyAsync("diff-period-one", Second);

                await session.CloseAsync();
            }

            var checkpointOneBytes = Directory.GetFiles(Path.Combine(folder, "checkpoint", cp1.Folder), "*", SearchOption.AllDirectories)
                .ToDictionary(path => path, File.ReadAllBytes);

            var cp2 = store.Create("beta", "Second milestone", Png, store.CaptureIdentity());
            Program.Check(checkpointOneBytes.All(file => File.ReadAllBytes(file.Key).SequenceEqual(file.Value)), "Saving another checkpoint never alters an earlier checkpoint");
            Program.Check(cp2.HistoryCount == 1, "Second checkpoint owns the changes since its own base");
            var stored = File.ReadAllBytes(Path.Combine(folder, "state/base.html"));
            var live = File.ReadAllBytes(Path.Combine(folder, "game.html"));
            Program.Check(!stored.SequenceEqual(live) && GameArchive.Expand(stored).SequenceEqual(live),
                "The new compressed baseline expands to the exact just-saved game");
            Program.Check(store.List().Single(item => item.Number == 1).HistoryCount == 1, "Earlier checkpoints keep their own closed applied history");
            Program.Check(store.ReadGame(cp1.Folder).SequenceEqual(saved), "Closing a period never rewrites its fixed starting game");
            using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(folder)))
            {
                var current = await TestUserPlanner.Create(new FileProjectStorage(folder)).ReadAsync("user", "slot-1");
                await TestUserPlanner.Create(new FileProjectStorage(folder)).WriteAsync("user", "slot-1", "{\"level\":8}", current!.Revision);

                await session.CloseAsync();
            }
            var cp3 = store.Create("release", "Release candidate", Png, store.CaptureIdentity());
            Program.Check(cp3.Number == 3 && Directory.GetFiles(Path.Combine(folder, "checkpoint", cp3.Folder), "*.bak", SearchOption.AllDirectories).Length == 0,
                "Each checkpoint has independent private state and excludes backup companions");
            await metadata.SaveLastAgentAsync("agent-b");

            await metadata.SaveIncludeScreenshotAsync(true);

            await metadata.SaveAgentPageAsync(new AgentPageDto("agent-a", "https://example.invalid/", "https://example.invalid/current-chat"));
            store.Restore(cp1.Folder);
            var restoredMetadata = await metadata.ReadAsync();
            Program.Check(restoredMetadata.AppliedHashes.SequenceEqual(receiptAtFirst), "Restore replaces only patch receipts with their checkpoint values");
            Program.Check(restoredMetadata.LastAgent == "agent-b" && restoredMetadata.IncludeScreenshot
                && restoredMetadata.Bindings["agent-a"] == binding
                && restoredMetadata.AgentPages["agent-a"].PageUrl == "https://example.invalid/current-chat",
                "Current agent selection, camera preference, routing and chat URLs survive without workspace restoration");
            Program.Check(Directory.GetFiles(Path.Combine(folder, "checkpoint", cp1.Folder), "diff-*.xml", SearchOption.AllDirectories).Length == 1,
                "Restore leaves the saved checkpoint history intact");
            Program.Check(store.List().Count == 1 && File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(saved), "Restore reinstates exact checkpoint game and deletes newer checkpoints");
            Program.Check(File.ReadAllText(Path.Combine(folder, "studio", "prompts.xml")) == "private prompt material", "Restore never replaces unrelated prompts");
            Program.Check(store.ReadRecords(cp1.Folder).Single(record => record.Kind == "user").PayloadJson.Contains("4"), "Checkpoint private data remains frozen after later saves");
            using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(folder)))
            {
                var rows = await session.ReadHistoryAsync();
                Program.Check(rows.Count == 1 && rows[0].State == HistoryStateEnum.Applied, "Restored diffs remain applied and lead from the restored base to the saved game");
                await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows[0].Name });
                Program.Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(GameArchive.Expand(originalBaseline)),
                    "Restored Undo reaches its exact HTML baseline");

                await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { rows[0].Name });
                Program.Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(saved), "Restored Redo returns exact checkpoint bytes");
                await session.CloseAsync();
            }
            var copiedRecord = Path.Combine(folder, "user/slot-1.json");
            var recordText = File.ReadAllText(copiedRecord);
            File.WriteAllText(copiedRecord, recordText.Replace("4", "5"));
            var cp4 = store.Create("beta", "Numbering follows remaining checkpoint folders", Png, store.CaptureIdentity());
            Program.Check(cp4.Number == 2, "Checkpoint creation increments the highest remaining folder number after restore");
            var payload = Path.Combine(folder, "checkpoint", cp1.Folder, "game.html");
            File.AppendAllText(payload, "tamper");
            var before = File.ReadAllBytes(Path.Combine(folder, "game.html"));
            Program.Expect<InvalidDataException>(() => store.Restore(cp1.Folder));
            Program.Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(before), "Damaged checkpoint is rejected before destructive restore");
            await FailureMatrixAsync();

            await CheckpointRecoveryChecks.RunAsync();

            await CheckpointDeletionChecks.RunAsync();
        }

        private static async Task FailureMatrixAsync()
        {
            var total = 0;
            using (var probe = new WorkspaceFixture())
            {
                await probe.Workspace.CreateAsync("Crash", probe.Game);
                var path = Path.Combine(probe.Root, "games/Crash");
                using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(path)))
                    await session.CloseAsync();
                var store = new CheckpointStore(path, _ => total++);
                store.Create("alpha", "Measured durable boundaries", Png, store.CaptureIdentity());
            }
            for (var stop = 1; stop <= total; stop++)
            {
                using var fixture = new WorkspaceFixture();
                await fixture.Workspace.CreateAsync("Crash", fixture.Game);
                var path = Path.Combine(fixture.Root, "games/Crash");
                var initial = File.ReadAllBytes(Path.Combine(path, "game.html"));
                using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(path)))
                    await session.CloseAsync();
                var count = 0;

                var store = new CheckpointStore(path, _ =>
                {
                    if (++count == stop)
                        throw new IOException(
                            "Injected checkpoint interruption");
                });

                try { store.Create("alpha", "Crash recovery", Png, store.CaptureIdentity()); }
                catch (IOException) { }
                Program.Check(count == stop, "Checkpoint durable fault boundary reached");
                if (File.Exists(Path.Combine(path, ".checkpoint-operation/transaction.xml")))
                    await WorkspaceFixture.ExpectAsync<InvalidOperationException>(() => ProjectSession.OpenAsync(new FileProjectStorage(path)));
                store = new CheckpointStore(path);
                store.Recover();
                store.Recover();
                Program.Check(File.ReadAllBytes(Path.Combine(path, "game.html")).SequenceEqual(initial), "Checkpoint interruption preserves exact committed game");
                Program.Check(Directory.Exists(Path.Combine(path, ".checkpoint-operation")) == false, "Checkpoint recovery removes temporary staging idempotently");
                using var reopened = await ProjectSession.OpenAsync(new FileProjectStorage(path));
                Program.Check((await reopened.ReadHistoryAsync()).Count == 0, "Checkpoint recovery reopens a verified empty active history");
                await reopened.CloseAsync();
            }
        }
    }
}
