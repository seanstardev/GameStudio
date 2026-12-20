using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class CheckpointGameChecks
    {
        internal static async Task RunAsync()
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("Willowmere", fixture.Game);
            var source = Path.Combine(fixture.Root, "games", "Willowmere");
            var storage = new FileProjectStorage(source);
            using (var session = await ProjectSession.OpenAsync(storage))
            {
                await session.ApplyAsync("diff-before-checkpoint", "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n");

                await session.CloseAsync();
            }
            var records = TestUserPlanner.Create(storage);
            await records.WriteAsync("user", "slot-1", "{\"level\":4}", null);

            await records.WriteAsync("user", "audio", "{\"volume\":0.4}", null);
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jN1sAAAAASUVORK5CYII=");
            var store = new CheckpointStore(source);
            var checkpoint = store.Create("alpha", "Starting point", png, store.CaptureIdentity());
            Directory.CreateDirectory(Path.Combine(source, "resource", "bundle", "nested"));
            File.WriteAllBytes(Path.Combine(source, "resource", "bundle", "nested", "image.bin"), new byte[] { 0, 1, 255, 2 });
            File.WriteAllText(Path.Combine(source, "resource", "bundle", "resource.xml"), "resource metadata dump");
            Directory.CreateDirectory(Path.Combine(source, "studio"));
            File.WriteAllText(Path.Combine(source, "studio", "prompts.xml"), "private prompts");
            var before = Snapshot(source);
            var phases = new List<string>();

            var result = await store.CreateGameAsync(checkpoint.Folder, "Willowmere (2)", new ProgressProbe(phases.Add));

            Program.Check(result.Outcome == MutationOutcomeEnum.Committed, "Checkpoint creates a separately committed new game");
            var target = Path.Combine(fixture.Root, "games", "Willowmere (2)");
            var savedGame = store.ReadGame(checkpoint.Folder);
            WorkspaceFixture.CheckFork(target, savedGame);
            Program.Check(File.ReadAllBytes(Path.Combine(target, "snap.png")).SequenceEqual(png), "Checkpoint screenshot becomes the new game's preview");
            var copiedRecords = TestUserPlanner.Create(new FileProjectStorage(target));
            Program.Check((await copiedRecords.ReadAsync("user", "slot-1"))!.PayloadJson.Contains("4")
                && (await copiedRecords.ReadAsync("user", "audio"))!.PayloadJson.Contains("0.4"),
                "Captured independent User records are copied independently");
            Program.Check(Snapshot(Path.Combine(source, "resource")).SequenceEqual(Snapshot(Path.Combine(target, "resource"))),
                "The complete current local resource dump copies byte for byte, including nested files and metadata");
            Program.Check(Directory.Exists(Path.Combine(target, "studio")) == false
                && Directory.Exists(Path.Combine(target, "checkpoint")) == false
                && Directory.Exists(Path.Combine(target, "state", "applied")) == false
                && Directory.Exists(Path.Combine(target, "state", "redo")) == false
                && Directory.Exists(Path.Combine(target, "state", "pending")) == false,
                "Source prompts, checkpoints, applied history, Redo and pending activities are not inherited");
            using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(target)))
            {
                Program.Check((await session.ReadHistoryAsync()).Count == 0, "New game opens with empty Undo and Redo history");
                await session.CloseAsync();
            }
            Program.Check(before.SequenceEqual(Snapshot(source)), "Creation leaves the original game and every checkpoint byte untouched");
            Program.Check(phases.Contains("Preparing checkpoint…") && phases.Contains("Copying resources…") && phases.Contains("Verifying new game…"),
                "Creation reports truthful preparation, resource-copy and verification phases");
            Program.Check(ProjectNamePolicy.SuggestCopyName("Willowmere", new[] { "willowmere (2)", "Willowmere (3)" }) == "Willowmere (4)",
                "Name suggestions find the next available number without case-sensitive collisions");
            Program.Check(ProjectNamePolicy.SuggestCopyName(new string('x', 80), Array.Empty<string>()).Length == 80,
                "Suggested names reserve suffix space within the existing path-safe length limit");
            Program.Check(ProjectNamePolicy.SuggestCopyName("Willowmere (special)", Array.Empty<string>()) == "Willowmere (special) (2)",
                "Existing brackets in user-chosen game names remain literal");
            await WorkspaceFixture.ExpectAsync<IOException>(() => store.CreateGameAsync(checkpoint.Folder, "willowmere (2)"));
            Program.Check(before.SequenceEqual(Snapshot(source)), "A destination collision leaves the source untouched");
            await WorkspaceFixture.ExpectAsync<ArgumentException>(() => store.CreateGameAsync(checkpoint.Folder, "../escape"));
            using (var cancel = new CancellationTokenSource())
            {
                cancel.Cancel();
                await WorkspaceFixture.ExpectAsync<OperationCanceledException>(() => store.CreateGameAsync(checkpoint.Folder, "Cancelled", cancellation: cancel.Token));
            }
            var resourceFile = Path.Combine(source, "resource", "bundle", "nested", "image.bin");
            var original = File.ReadAllBytes(resourceFile);

            var failure = await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() => store.CreateGameAsync(checkpoint.Folder, "Failed copy", new ProgressProbe(phase =>
            {
                if (phase == "Copying resources…")
                    File.WriteAllBytes(resourceFile, new byte[] { 9 });
            })));

            Program.Check(failure.Result.Outcome == MutationOutcomeEnum.NotApplied
                && Directory.Exists(Path.Combine(fixture.Root, "games", "Failed copy")) == false
                && Directory.GetDirectories(Path.Combine(fixture.Root, "games"), ".new-game-*").Length == 0,
                "A changed resource aborts before publication and removes only verified operation-owned staging");
            File.WriteAllBytes(resourceFile, original);

            var recovery = await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() => store.CreateGameAsync(checkpoint.Folder, "Recovery copy", new ProgressProbe(phase =>
            {
                if (phase == "Copying resources…")
                {
                    var stage = Directory.GetDirectories(Path.Combine(fixture.Root, "games"), ".new-game-*").Single();
                    File.WriteAllText(Path.Combine(stage, "foreign.txt"), "keep this external file");
                    File.WriteAllBytes(resourceFile, new byte[] { 8 });
                }
            })));

            Program.Check(recovery.Result.Outcome == MutationOutcomeEnum.RecoveryRequired
                && File.ReadAllText(Path.Combine(fixture.Root, "games", recovery.Result.RecoveryNames.Single(), "foreign.txt")) == "keep this external file",
                "Cleanup preserves unexpected staging files and reports recovery instead of deleting them");
            File.WriteAllBytes(resourceFile, original);
            var checkpointGame = Path.Combine(source, "checkpoint", checkpoint.Folder, "game.html");
            var originalGame = File.ReadAllBytes(checkpointGame);
            File.WriteAllText(checkpointGame, "corrupt");
            await WorkspaceFixture.ExpectAsync<InvalidDataException>(() => store.CreateGameAsync(checkpoint.Folder, "Corrupt checkpoint"));
            Program.Check(Directory.Exists(Path.Combine(fixture.Root, "games", "Corrupt checkpoint")) == false,
                "Checkpoint integrity failure never publishes a new game");
            File.WriteAllBytes(checkpointGame, originalGame);
            Program.Check(before.SequenceEqual(Snapshot(source)), "Failure checks leave original game and checkpoint state intact after fixture repair");
        }

        private static string[] Snapshot(string folder)
            => Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => Path.GetRelativePath(folder, path) + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))).ToArray();

        private sealed class ProgressProbe : IProgress<string>
        {
            private readonly Action<string> _report;

            internal ProgressProbe(Action<string> report)
            {
                _report = report
                    ?? throw new ArgumentNullException(nameof(report));
            }

            public void Report(string value)
                => _report(value);
        }
    }
}
