using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ProjectCopyChecks
    {
        internal static async Task RunAsync()
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("Base", fixture.Game);
            var source = Path.Combine(fixture.Root, "games", "Base");
            var storage = new FileProjectStorage(source);
            using (var session = await ProjectSession.OpenAsync(storage))
            {
                await session.ApplyAsync("diff-one", "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n");

                await session.ApplyAsync("diff-two", "*** Begin Patch\n*** Update File: x.js\n@@\n-A\n+B\n*** End Patch\n");

                var history = await session.ReadHistoryAsync();

                await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { history.First().Name });

                await session.CloseAsync();
            }
            var records = TestUserPlanner.Create(storage);
            await records.WriteAsync("user", "slot", "{\"level\":3}", null);

            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a++sAAAAASUVORK5CYII=");
            File.WriteAllBytes(Path.Combine(source, "snap.png"), png);
            Directory.CreateDirectory(Path.Combine(source, "resource", "bundle", "nested"));
            File.WriteAllText(Path.Combine(source, "resource", "bundle", ".resource.json"), "resource metadata");
            File.WriteAllBytes(Path.Combine(source, "resource", "bundle", "nested", "image.bin"), new byte[] { 0, 255, 3 });
            File.WriteAllBytes(Path.Combine(source, "resource", "bundle", ".icon.png"), png);
            Directory.CreateDirectory(Path.Combine(source, "studio", "snap"));
            File.WriteAllText(Path.Combine(source, "studio", "prompts.xml"), "private prompts");
            File.WriteAllBytes(Path.Combine(source, "studio", "snap", "1.png"), png);
            Directory.CreateDirectory(Path.Combine(source, "state", "pending"));
            File.WriteAllText(Path.Combine(source, "state", "pending", "ready.xml"), "pending updates are not a copy input");
            Directory.CreateDirectory(Path.Combine(source, "checkpoint", "old"));
            File.WriteAllText(Path.Combine(source, "checkpoint", "old", "checkpoint.xml"), "old checkpoint");
            File.WriteAllText(Path.Combine(source, "user", "old.json.bak"), "backup");
            var before = Snapshot(source);
            var copies = new ProjectCopyStore(fixture.Root);
            var selected = await copies.InspectAsync("base");
            Program.Check(selected.Name == "Base" && selected.HasSavedProgress && selected.SuggestedName == "Base (2)",
                "Copy inspection resolves a closed source, saved progress and an available suggested name");
            var phases = new CopyProgress();
            var withProgress = await copies.CreateAsync(new ProjectCopyRequestDto(selected, "With progress", true), phases);
            var withoutProgress = await copies.CreateAsync(new ProjectCopyRequestDto(selected, "Without progress", false));
            Program.Check(withProgress.Outcome == MutationOutcomeEnum.Committed && withoutProgress.Outcome == MutationOutcomeEnum.Committed,
                "Closed game copies publish independent destinations with either progress choice");
            foreach (var name in new[] { "With progress", "Without progress" })
            {
                var target = Path.Combine(fixture.Root, "games", name);
                WorkspaceFixture.CheckFork(target, File.ReadAllBytes(Path.Combine(source, "game.html")));
                Program.Check(Snapshot(Path.Combine(target, "resource")).Select(WithoutTime).SequenceEqual(Snapshot(Path.Combine(source, "resource")).Select(WithoutTime)),
                    "Every local resource payload and metadata file copies independently");
                Program.Check(File.ReadAllBytes(Path.Combine(target, "snap.png")).SequenceEqual(png)
                    && Directory.Exists(Path.Combine(target, "studio")) == false && Directory.Exists(Path.Combine(target, "checkpoint")) == false
                    && Directory.Exists(Path.Combine(target, "state", "pending")) == false && Directory.Exists(Path.Combine(target, "state", "redo")) == false,
                    "Copy carries only current preview and excludes pending updates, Redo, checkpoints and Studio state");
                var opened = await fixture.Workspace.OpenAsync(name);

                try
                {
                    Program.Check((await opened.Session.ReadHistoryAsync()).Count == 0, "New game opens with empty Undo/Redo history");
                }
                finally
                {
                    await opened.CloseAsync();
                }
            }
            var copied = TestUserPlanner.Create(new FileProjectStorage(Path.Combine(fixture.Root, "games", "With progress")));
            Program.Check((await copied.ReadAsync("user", "slot"))!.PayloadJson == "{\"level\":3}"
                && File.Exists(Path.Combine(fixture.Root, "games", "With progress", "user", "old.json.bak")) == false,
                "Include saved progress copies current records exactly without backups");
            Program.Check(Directory.Exists(Path.Combine(fixture.Root, "games", "Without progress", "user")) == false,
                "Unchecked saved progress creates no User records");
            Program.Check(before.SequenceEqual(Snapshot(source)), "Creation leaves every source file and modified date untouched, including pending and Redo");
            Program.Check(phases.Messages.Contains("Preparing base game…") && phases.Messages.Contains("Copying resources…") && phases.Messages.Contains("Verifying new game…"),
                "Copy progress reports preparation, resource copying and verification");
            await WorkspaceFixture.ExpectAsync<IOException>(() => copies.CreateAsync(new ProjectCopyRequestDto(selected, "Base", true)));

            await fixture.Workspace.CreateAsync("Empty", fixture.Game);
            var emptyUser = Path.Combine(fixture.Root, "games", "Empty", "user");
            Directory.CreateDirectory(emptyUser);
            File.WriteAllText(Path.Combine(emptyUser, "old.json.bak"), "backup only");
            File.WriteAllText(Path.Combine(emptyUser, "unfinished.tmp"), "not a current save");
            var empty = await copies.InspectAsync("Empty");
            Program.Check(empty.HasSavedProgress == false, "Backup and temporary files alone do not expose a progress option");
            var live = await fixture.Workspace.OpenAsync("Empty");

            try
            {
                await WorkspaceFixture.ExpectAsync<WorkspaceProjectInUseException>(() => copies.InspectAsync("Empty"));

                await WorkspaceFixture.ExpectAsync<WorkspaceProjectInUseException>(() => copies.CreateAsync(new ProjectCopyRequestDto(empty, "Blocked", true)));
            }
            finally
            {
                await live.CloseAsync();
            }
            using (var cancellation = new CancellationTokenSource())
            {
                cancellation.Cancel();

                await WorkspaceFixture.ExpectAsync<OperationCanceledException>(() => copies.CreateAsync(new ProjectCopyRequestDto(selected, "Cancelled", true), cancellation: cancellation.Token));
            }
            File.WriteAllText(Path.Combine(source, "state", "transition.xml"), "interrupted operation");

            await WorkspaceFixture.ExpectAsync<IOException>(() => copies.InspectAsync("Base"));
            File.Delete(Path.Combine(source, "state", "transition.xml"));
            var original = File.ReadAllBytes(Path.Combine(source, "game.html"));
            File.WriteAllBytes(Path.Combine(source, "game.html"), fixture.Game);

            await WorkspaceFixture.ExpectAsync<IOException>(() => copies.CreateAsync(new ProjectCopyRequestDto(selected, "Stale", true)));
            File.WriteAllBytes(Path.Combine(source, "game.html"), original);
            var changing = Path.Combine(source, "resource", "bundle", "nested", "image.bin");

            await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() => copies.CreateAsync(new ProjectCopyRequestDto(selected, "Changed file", true), new CopyProgress(changing)));
            Program.Check(Directory.Exists(Path.Combine(fixture.Root, "games", "Changed file")) == false
                && Directory.GetDirectories(Path.Combine(fixture.Root, "games"), ".new-game-*").Length == 0,
                "Changed resource aborts publication and removes only verified operation-owned staging");
            await LinkAsync(copies, selected, source, fixture.Root);

            Program.Expect<ArgumentNullException>(() => new ProjectCopyStore(null!));
            Program.Expect<ArgumentException>(() => new ProjectCopyStore(" "));
            Program.Expect<ArgumentNullException>(() => copies.CreateAsync(null!));
            Program.Expect<ArgumentNullException>(() => new ProjectCopyRequestDto(null!, "Copy", true));
            Program.Expect<ArgumentNullException>(() => new ProjectCopyRequestDto(selected, null!, true));
            Program.Expect<ArgumentException>(() => copies.CreateAsync(new ProjectCopyRequestDto(selected, "../escape", true)));
        }

        private static async Task LinkAsync(ProjectCopyStore copies, ProjectCopySourceDto selected, string source, string workspace)
        {
            var outside = Path.Combine(workspace, "outside-resource.txt");
            var link = Path.Combine(source, "resource", "bundle", "escaped.txt");
            File.WriteAllText(outside, "must not be copied or changed");

            try
            {
                File.CreateSymbolicLink(link, outside);
            }
            catch (Exception error) when (error is PlatformNotSupportedException or UnauthorizedAccessException)
            {
                Console.WriteLine("UNVERIFIED symbolic-link copy protection: " + error.Message);

                return;
            }

            try
            {
                await WorkspaceFixture.ExpectAsync<UnauthorizedAccessException>(() => copies.CreateAsync(new ProjectCopyRequestDto(selected, "Linked source", false)));

                Program.Check(File.ReadAllText(outside) == "must not be copied or changed"
                    && Directory.Exists(Path.Combine(workspace, "games", "Linked source")) == false,
                    "Copy rejects a resource symlink without touching its target or publishing a new game");
            }
            finally
            {
                File.Delete(link);
            }
        }

        private static string[] Snapshot(string folder)
            => Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => Path.GetRelativePath(folder, path) + "|" + ContentIdentity.Hash(File.ReadAllBytes(path)) + "|" + File.GetLastWriteTimeUtc(path).Ticks).ToArray();

        private static string WithoutTime(string entry)
            => entry.Substring(0, entry.LastIndexOf('|'));

        private sealed class CopyProgress : IProgress<string>
        {
            private readonly string? _changeFile;
            internal List<string> Messages { get; } = new();

            internal CopyProgress(string? changeFile = null)
            {
                _changeFile = changeFile;
            }

            public void Report(string value)
            {
                Messages.Add(value);
                if (value == "Copying resources…" && _changeFile != null)
                    File.WriteAllText(_changeFile, "changed by the fixture after source inspection");
            }
        }
    }
}
