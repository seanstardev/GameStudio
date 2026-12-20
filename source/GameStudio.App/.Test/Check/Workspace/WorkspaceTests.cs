using System;
using System.IO;

namespace GameStudio.App
{
    internal static class WorkspaceTests
    {
        public static void Run(string root)
        {
            var workspace = Path.Combine(root, "workspace");
            NativeProjectFixture.Directories(workspace);
            var projects = Path.Combine(workspace, "Workspace", "games");
            Directory.CreateDirectory(projects);

            var template = Path.Combine(NativeProjectFixture.Checkout, "source", "GameStudio.Content", "Data", "Template", "game-template.html");
            File.Copy(template, Path.Combine(workspace, "Data", "Template", "game-template.html"));
            File.WriteAllText(Path.Combine(workspace, "Data", "index.html"), "trusted shell");
            File.Copy(Path.Combine(NativeProjectFixture.Checkout, "source", "GameStudio.Content", "Data", "Agent", "agent-reference.txt"), Path.Combine(workspace, "Data", "Agent", "agent-reference.txt"));
            NativeWorkspaceAdapter.Create(workspace, "One");

            foreach (var name in new[] { ".", "..", "../escape", "CON", "con.txt", "COM¹", "LPT9", "bad:name", "name.", "name " })
            {
                try
                {
                    NativeWorkspaceAdapter.Create(workspace, name);
                    throw new InvalidOperationException(
                        "Unsafe name accepted: " + name);
                }
                catch (ArgumentException)
                {
                    // The original invalid name must fail rather than being silently changed.
                }
            }

            try
            {
                NativeWorkspaceAdapter.Create(workspace, "one");
                throw new InvalidOperationException(
                    "Case-insensitive duplicate project was accepted.");
            }
            catch (IOException)
            {
                // Existing project bytes remain unchanged.
            }

            NativeWorkspaceAdapter.Create(workspace, "Two");
            var descriptions = NativeWorkspaceAdapter.Describe(workspace);
            Check(descriptions.Count == 2 && descriptions[0].Name == "One" && descriptions[1].Name == "Two",
                "Project descriptions are alphabetically ordered");

            Check(descriptions[0].Size == new FileInfo(Path.Combine(projects, "One", "game.html")).Length
                && descriptions[0].CreatedAt.Kind == DateTimeKind.Utc && descriptions[0].ModifiedAt.Kind == DateTimeKind.Utc,
                "Project menu reports game bytes and UTC folder creation/game modification times");

            var modified = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(Path.Combine(projects, "One", "game.html"), modified);
            Check(NativeWorkspaceAdapter.Describe(workspace)[0].ModifiedAt == modified,
                "Project menu metadata is refreshed from disk without reading game contents");
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a++sAAAAASUVORK5CYII=");
            var preview = new GameStudio.Engine.ProjectPreviewStore(new GameStudio.Engine.FileProjectStorage(Path.Combine(projects, "One")));
            preview.SaveAsync(png).GetAwaiter().GetResult();
            var withPreview = NativeWorkspaceAdapter.Describe(workspace);
            var copied = withPreview[0].CopyPreview()!;
            copied[0] = 0;
            Check(withPreview[0].CopyPreview()![0] == 137 && withPreview[1].CopyPreview() == null,
                "Project preview bytes are immutable and belong to the correct game");
            using var one = new ProjectFilesProxy(workspace, true, "One", true);
            using var two = new ProjectFilesProxy(workspace, true, "Two", true);
            NativeProjectFixture.Connect(one);
            NativeProjectFixture.Connect(two);
            one.SetBusy(true);

            Check(two.CaptureSource().CopyHtml().Length > 0, "Pending work on one project does not block another");
            NativeProjectFixture.Rejects<InvalidOperationException>(
                () => one.Rename("Blocked"), "Rename is blocked while that game's work is pending");
            one.SetBusy(false);
            using var landing = new ProjectFilesProxy(workspace, true, null, true);

            Check(landing.HasProject == false, "An empty session never silently opens another game");
            Check(File.ReadAllText(Path.Combine(workspace, "Data", "index.html")) == "trusted shell", "Workspace operations preserve shell bytes");
            var created = GameStudio.Engine.ContainerCodec.Read(File.ReadAllText(one.ActiveGamePath));
            Check(created.GameUid != GameStudio.Engine.ContainerCodec.Read(File.ReadAllText(template)).GameUid,
                "Creation assigns an independent game UID");
            var archive = File.ReadAllBytes(Path.Combine(projects, "One", "state", "base.html"));
            Check(File.ReadAllBytes(one.ActiveGamePath).AsSpan().SequenceEqual(GameStudio.Engine.GameArchive.Expand(archive)),
                "The initial history baseline matches the independent game");
            var files = two;
            files.Engine!.Session.ApplyAsync("diff-rename-fixture", "*** Begin Patch\n*** Add File: agents_docs/rename.md\n+Real rename history\n*** End Patch\n").GetAwaiter().GetResult();
            var originalGame = File.ReadAllBytes(files.ActiveGamePath);
            var historyBytes = File.ReadAllBytes(Path.Combine(projects, "Two", "state", "applied", "diff-rename-fixture.xml"));
            files.Engine.PrivateRecords.WriteAsync("user", "slot-1", "{\"level\":1}", null).GetAwaiter().GetResult();
            var userBytes = File.ReadAllBytes(Path.Combine(projects, "Two", "user", "slot-1.json"));
            files.SetBusy(true);
            NativeProjectFixture.Rejects<InvalidOperationException>(
                () => files.Rename("Renamed"), "Rename is rejected during pending AI work");
            files.SetBusy(false);
            NativeProjectFixture.Rejects<IOException>(
                () => files.Rename("One"), "Rename refuses destination collisions");
            NativeProjectFixture.Rejects<ArgumentException>(
                () => files.Rename("../escape"), "Rename refuses traversal names");
            using var watcher = new FileSystemWatcher(Path.Combine(projects, "Two")) { EnableRaisingEvents = true };
            files.Rename("Renamed");
            Check(files.Engine!.IsClosing == false, "An actively watched project reopens its pinned native engine after rename");
            Check(files.ActiveProjectName == "Renamed" && File.ReadAllBytes(files.ActiveGamePath).AsSpan().SequenceEqual(originalGame), "Rename updates the active scope without changing game bytes");
            Check(File.ReadAllBytes(Path.Combine(projects, "Renamed", "user", "slot-1.json")).AsSpan().SequenceEqual(userBytes), "Rename preserves player data");
            Check(File.ReadAllBytes(Path.Combine(projects, "Renamed", "state", "applied", "diff-rename-fixture.xml")).AsSpan().SequenceEqual(historyBytes), "Rename preserves exact history");
            Check(files.Engine!.Name == "Renamed", "Renamed project reconnects only to its new scope");
            files.Rename("renamed");
            Check(Array.Exists(Directory.GetDirectories(projects), directory => Path.GetFileName(directory) == "renamed"), "Case-only rename changes the actual directory casing");
            Check(File.ReadAllText(Path.Combine(workspace, "Data", "index.html")) == "trusted shell", "Project rename leaves the trusted shell unchanged");
        }

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
