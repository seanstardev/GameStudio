using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class CheckpointDeletionChecks
    {
        private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jN1sAAAAASUVORK5CYII=");

        internal static async Task RunAsync()
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("Deletion", fixture.Game);
            var root = Path.Combine(fixture.Root, "games", "Deletion");
            var store = new CheckpointStore(root);
            var storage = new FileProjectStorage(root);
            var records = TestUserPlanner.Create(storage);
            var first = store.Create("alpha", "First", Png, store.CaptureIdentity());
            var record = await records.WriteAsync("user", "slot", "{\"level\":1}", null);
            var middle = store.Create("beta", "Middle", Png, store.CaptureIdentity());
            await records.WriteAsync("user", "slot", "{\"level\":2}", record.Record!.Revision);
            var latest = store.Create("release", "Latest", Png, store.CaptureIdentity());
            var live = File.ReadAllBytes(Path.Combine(root, "game.html"));
            var baseline = File.ReadAllBytes(Path.Combine(root, "state/base.html"));
            var firstIdentity = store.DeletionIdentity(first.Folder);
            var latestIdentity = store.DeletionIdentity(latest.Folder);
            var bin = new FixtureBin(Path.Combine(fixture.Root, "trash"));
            var result = store.Delete(middle.Folder, store.DeletionIdentity(middle.Folder), bin);
            Program.Check(result.Outcome == MutationOutcomeEnum.Committed && store.List().Select(item => item.Number).SequenceEqual(new long[] { 3, 1 }),
                "Deleting a middle checkpoint leaves a numbering gap without renumbering survivors");
            Program.Check(store.DeletionIdentity(first.Folder) == firstIdentity && store.DeletionIdentity(latest.Folder) == latestIdentity,
                "Deleting one checkpoint preserves every byte of surviving checkpoints");
            Program.Check(Directory.GetFiles(bin.Destination, "game.html", SearchOption.AllDirectories).Length == 1,
                "Recycling moves the entire checkpoint folder through the host capability");
            store.Delete(latest.Folder, latestIdentity, bin);
            var reused = store.Create("beta", "Reused highest folder number", Png, store.CaptureIdentity());
            Program.Check(reused.Number == 2, "The next number is the highest remaining checkpoint folder number plus one");
            bin.Fail = true;
            var identity = store.DeletionIdentity(reused.Folder);
            result = store.Delete(reused.Folder, identity, bin);
            Program.Check(result.Outcome == MutationOutcomeEnum.NotApplied && result.CanDeletePermanently
                && store.DeletionIdentity(reused.Folder) == identity, "Recycle failure preserves the target and offers a separately confirmed permanent operation");
            var calls = bin.Calls;
            using (var cancellation = new CancellationTokenSource())
            {
                cancellation.Cancel();
                Program.Expect<OperationCanceledException>(() => store.Delete(reused.Folder, identity, bin, false, cancellation.Token));
            }
            Program.Check(bin.Calls == calls && store.DeletionIdentity(reused.Folder) == identity,
                "Cancelled deletion never calls the Recycle Bin and cancelled permanent confirmation leaves files intact");
            var extra = Path.Combine(root, "checkpoint", reused.Folder, "extra.txt");
            File.WriteAllText(extra, "Changed after confirmation");
            Program.Expect<IOException>(() => store.Delete(reused.Folder, identity, bin));
            Program.Check(bin.Calls == calls, "Changed checkpoint contents are rejected before an OS deletion attempt");
            File.Delete(extra);
            var outside = Path.Combine(fixture.Root, "outside");
            Directory.CreateDirectory(outside);
            Directory.CreateSymbolicLink(extra, outside);
            Program.Expect<UnauthorizedAccessException>(() => store.Delete(reused.Folder, identity, bin, true));
            Directory.Delete(extra);
            Program.Expect<ArgumentException>(() => store.Delete("../Deletion", identity, bin, true));
            result = store.Delete(reused.Folder, identity, null, true);
            Program.Check(result.Outcome == MutationOutcomeEnum.Committed && store.List().Count == 1,
                "Explicit permanent deletion removes only the confirmed checkpoint");
            bin.Fail = false;
            bin.RemoveThenFail = true;
            result = store.Delete(first.Folder, firstIdentity, bin);
            Program.Check(result.Outcome == MutationOutcomeEnum.CommittedWithWarning && result.CanDeletePermanently == false && store.List().Count == 0,
                "A native error after removal is reported as removed-with-warning without retrying");
            var reset = store.Create("alpha", "After deleting every checkpoint", Png, store.CaptureIdentity());
            Program.Check(reset.Number == 1, "An empty checkpoint folder starts numbering at one again");
            bin.RemoveThenFail = false;
            bin.DamageThenFail = true;
            result = store.Delete(reset.Folder, store.DeletionIdentity(reset.Folder), bin);
            Program.Check(result.Outcome == MutationOutcomeEnum.RecoveryRequired && result.CanDeletePermanently == false,
                "Interrupted or partial deletion is reported honestly and cannot enable the permanent fallback");
            Program.Check(File.ReadAllBytes(Path.Combine(root, "game.html")).SequenceEqual(live)
                && File.ReadAllBytes(Path.Combine(root, "state/base.html")).SequenceEqual(baseline),
                "Successful, failed and interrupted checkpoint deletions never change the live game or its baseline");
            Program.Check((await records.ReadAsync("user", "slot"))!.PayloadJson.Contains("2"),
                "Checkpoint deletion preserves current private User saves");

            await RestoreHistoryAsync();
        }

        private static async Task RestoreHistoryAsync()
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("History", fixture.Game);
            var root = Path.Combine(fixture.Root, "games", "History");
            var storage = new FileProjectStorage(root);
            var original = File.ReadAllBytes(Path.Combine(root, "game.html"));
            using (var session = await ProjectSession.OpenAsync(storage))
            {
                await session.ApplyAsync("diff-before-checkpoint-deletion", "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n");

                await session.CloseAsync();
            }
            var store = new CheckpointStore(root);
            var first = store.Create("alpha", "History-bearing survivor", Png, store.CaptureIdentity());
            var saved = store.ReadGame(first.Folder);
            var records = TestUserPlanner.Create(storage);
            var record = await records.WriteAsync("user", "slot", "{\"level\":1}", null);
            var middle = store.Create("beta", "Deleted middle", Png, store.CaptureIdentity());
            await records.WriteAsync("user", "slot", "{\"level\":2}", record.Record!.Revision);
            var latest = store.Create("release", "Latest survivor", Png, store.CaptureIdentity());
            var bin = new FixtureBin(Path.Combine(fixture.Root, "trash"));
            var identity = store.DeletionIdentity(middle.Folder);
            var held = await storage.AcquireMutationAsync();
            using var cancellation = new CancellationTokenSource();
            var blocked = Task.Run(() => store.Delete(middle.Folder, identity, bin, false, cancellation.Token));

            try
            {
                await Task.Delay(80);
                Program.Check(blocked.IsCompleted == false && bin.Calls == 0,
                    "Checkpoint deletion waits for the same mutation lease as capture, restore and copying");
                cancellation.Cancel();

                var cancelled = false;

                try { await blocked; }
                catch (OperationCanceledException) { cancelled = true; }
                Program.Check(cancelled && bin.Calls == 0, "Cancellation while waiting for checkpoint admission has no destructive effect");
            }
            finally
            {
                cancellation.Cancel();
                held.Dispose();
                await held.Completion;
            }
            var checkpointPath = Path.Combine(root, "checkpoint", middle.Folder);
            File.WriteAllText(Path.Combine(checkpointPath, "a.txt"), "Deleted before the locked file");
            identity = store.DeletionIdentity(middle.Folder);
            using (var locked = new FileStream(Path.Combine(checkpointPath, "game.html"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var partial = store.Delete(middle.Folder, identity, null, true);
                Program.Check(partial.Outcome == MutationOutcomeEnum.RecoveryRequired && partial.CanDeletePermanently == false
                    && File.Exists(Path.Combine(checkpointPath, "checkpoint.xml")),
                    "Interrupted permanent deletion retains the manifest until payload removal completes and reports the partial result");
            }
            identity = store.DeletionIdentity(middle.Folder);
            store.Delete(middle.Folder, identity, bin);
            store.Restore(latest.Folder);
            Program.Check(File.ReadAllBytes(Path.Combine(root, "game.html")).SequenceEqual(saved),
                "A surviving newer checkpoint restores normally across a deleted middle checkpoint");
            var copied = await store.CreateGameAsync(first.Folder, "Copied survivor");
            Program.Check(copied.Outcome == MutationOutcomeEnum.Committed,
                "A remaining checkpoint still creates a separate game under the shared deletion lease");
            store.Restore(first.Folder);
            using var restored = await ProjectSession.OpenAsync(new FileProjectStorage(root));
            var rows = await restored.ReadHistoryAsync();
            await restored.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows.Single().Name });
            Program.Check(File.ReadAllBytes(Path.Combine(root, "game.html")).SequenceEqual(original),
                "Undo from a surviving checkpoint reaches its byte-exact HTML base after deletion");

            await restored.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { rows.Single().Name });
            Program.Check(File.ReadAllBytes(Path.Combine(root, "game.html")).SequenceEqual(saved),
                "Redo restores the surviving checkpoint's exact game after deletion and reopen");

            await restored.CloseAsync();
        }

        private sealed class FixtureBin : IWorkspaceRecycleBin
        {
            internal string Destination { get; }
            internal bool Fail { get; set; }
            internal bool RemoveThenFail { get; set; }
            internal bool DamageThenFail { get; set; }
            internal int Calls { get; private set; }

            internal FixtureBin(string destination)
            {
                Destination = destination
                    ?? throw new ArgumentNullException(nameof(destination));

                Directory.CreateDirectory(destination);
            }

            public void Recycle(string folder)
            {
                Calls++;
                if (DamageThenFail)
                    File.Delete(Path.Combine(folder, "game.html"));
                if (Fail || DamageThenFail)
                    throw new IOException(
                        "Fixture recycle failure");
                Directory.Move(folder, Path.Combine(Destination, Guid.NewGuid().ToString("N")));
                if (RemoveThenFail)
                    throw new IOException(
                        "Fixture error after recycling");
            }
        }
    }
}
