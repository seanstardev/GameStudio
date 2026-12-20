using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class StateLayoutChecks
    {
        internal static async Task RunAsync()
        {
            foreach (var path in new[] { "history-base.xml", "history-state.xml", "history/diff-old.xml", "history/redo/diff-old.xml", "pending-updates/ready.xml", "diffs/diff-old.patch", "studio-state.xml", "prompts.xml" })
                Program.Expect<UnauthorizedAccessException>(() => ProjectResourcePolicy.ValidateFile(path));

            foreach (var path in new[] { "state/base.html", "state/applied/diff-new.xml", "state/redo/diff-new.xml", "state/pending/ready.xml", "state/transition.xml", "state/stage.xml", "studio/studio-state.xml" })
            {
                ProjectResourcePolicy.ValidateFile(path);
                Program.Check(true, "Current state path is admitted: " + path);
            }

            foreach (var path in new[] { "studio/prompts.xml", "studio/studio-state.xml", "checkpoint/1-checkpoint-alpha-X/game.html", "resource/picture.svg" })
            {
                Program.Rejected(() => V4aParser.Parse("*** Begin Patch\n*** Delete File: " + path + "\n*** End Patch\n"));
                Program.Rejected(() => AiderParser.Parse(path + "\n<<<<<<< SEARCH\na\n=======\nb\n>>>>>>> REPLACE\n"));
            }

            Program.Check(typeof(ProjectSession).GetMethod("ImportInboxAsync") == null
                && typeof(ProjectSession).GetMethod("PrepareInboxAsync") == null,
                "The disk-inbox runtime API is removed");

            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("State Game", fixture.Game);
            var folder = Path.Combine(fixture.Root, "games", "State Game");
            var initial = File.ReadAllBytes(Path.Combine(folder, "game.html"));
            var storage = new FileProjectStorage(folder);
            byte[] saved;
            using (var session = await ProjectSession.OpenAsync(storage))
            {
                await session.ApplyAsync("diff-one", "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n");
                saved = File.ReadAllBytes(Path.Combine(folder, "game.html"));
                await session.ApplyAsync("diff-two", "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n");

                await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { "diff-two.xml" });

                await session.CloseAsync();
            }

            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jN1sAAAAASUVORK5CYII=");
            var store = new CheckpointStore(folder);
            var checkpoint = store.Create("beta", "Closes the applied branch", png, store.CaptureIdentity());
            Program.Check(checkpoint.HistoryCount == 1, "Checkpoint excludes the outstanding Redo continuation");
            Program.Check(Directory.GetFiles(Path.Combine(folder, "state"), "diff-*.xml", SearchOption.AllDirectories).Length == 0, "Checkpoint creation clears live applied and Redo only after publication");
            Program.Check(GameArchive.Expand(File.ReadAllBytes(Path.Combine(folder, "state/base.html"))).SequenceEqual(saved), "Live baseline is the exact just-saved head");
            var captured = Path.Combine(folder, "checkpoint", checkpoint.Folder);
            Program.Check(GameArchive.Expand(File.ReadAllBytes(Path.Combine(captured, "state/base.html"))).SequenceEqual(initial), "Saved checkpoint retains its own original starting bytes");
            Program.Check(Directory.Exists(Path.Combine(captured, "state/redo")) == false && Directory.Exists(Path.Combine(captured, "state/pending")) == false, "Checkpoint has neither pending nor Redo state");
            store.Restore(checkpoint.Folder);
            Program.Check(store.CanCreate() == false, "Restoring the latest checkpoint does not enable an identical capture");
            using var restored = await ProjectSession.OpenAsync(new FileProjectStorage(folder));
            var history = await restored.ReadHistoryAsync();
            Program.Check(history.Count == 1 && history[0].State == HistoryStateEnum.Applied, "Restore reinstates the closed applied branch");
            var before = File.ReadAllBytes(Path.Combine(folder, "game.html"));
            File.WriteAllBytes(Path.Combine(folder, "state/base.html"), new byte[] { 1, 2, 3 });
            await WorkspaceFixture.ExpectAsync<InvalidDataException>(() => restored.PreparePatchAsync("diff-bad-base", "*** Begin Patch\n*** Add File: note.md\n+note\n*** End Patch\n"));
            Program.Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(before), "Damaged raw baseline refuses mutation without changing the working game");
            await restored.CloseAsync();
        }
    }
}
