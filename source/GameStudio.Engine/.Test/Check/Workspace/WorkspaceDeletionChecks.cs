using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class WorkspaceDeletionChecks
    {
        internal static async Task RunAsync()
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("Delete (2)", fixture.Game);

            await fixture.Workspace.CreateAsync("Keep", fixture.Game);
            var folder = Path.Combine(fixture.Root, "games", "Delete (2)");
            Directory.CreateDirectory(Path.Combine(folder, "checkpoint", "one"));
            Directory.CreateDirectory(Path.Combine(folder, "checkpoint", "two"));
            Directory.CreateDirectory(Path.Combine(folder, "resource", "nested"));
            File.WriteAllText(Path.Combine(folder, "resource", "nested", "file.txt"), "source asset");
            Directory.CreateDirectory(Path.Combine(fixture.Root, "resource"));
            File.WriteAllText(Path.Combine(fixture.Root, "resource", "global.txt"), "global data");
            Directory.CreateDirectory(Path.Combine(fixture.Root, "browser-data"));
            File.WriteAllText(Path.Combine(fixture.Root, "browser-data", "cookies.fixture"), "private test sign-ins");
            var bin = new TestBin(Path.Combine(fixture.Root, "trash"));
            var workspace = new ProjectWorkspace(new FileWorkspaceStorage(fixture.Root, bin), new EngineIdentitySource());
            var hash = ContentIdentity.Hash(File.ReadAllBytes(Path.Combine(folder, "game.html")));
            var before = Snapshot(folder);
            var keep = Snapshot(Path.Combine(fixture.Root, "games", "Keep"));

            await WorkspaceFixture.ExpectAsync<ArgumentException>(() => workspace.DeleteAsync("../outside", hash, 2));

            await WorkspaceFixture.ExpectAsync<IOException>(() => workspace.DeleteAsync("Delete (2)", new string('0', 64), 2));

            await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() => workspace.DeleteAsync("Delete (2)", hash, 1));
            Program.Check(bin.Calls == 0 && before.SequenceEqual(Snapshot(folder)), "Unsafe paths, stale source and changed checkpoint counts never reach recycling");
            using (var cancel = new CancellationTokenSource())
            {
                cancel.Cancel();
                await WorkspaceFixture.ExpectAsync<OperationCanceledException>(() => workspace.DeleteAsync("Delete (2)", hash, 2, cancel.Token));
            }
            Program.Check(bin.Calls == 0, "Cancellation before admission never invokes the recycling provider");
            using (var opened = await fixture.Workspace.OpenAsync("Delete (2)"))
            {
                await WorkspaceFixture.ExpectAsync<WorkspaceProjectInUseException>(() => workspace.DeleteAsync("Delete (2)", hash, 2));

                await opened.CloseAsync();
            }
            Program.Check(bin.Calls == 0, "Another live project's lease prevents deletion until it drains");
            var link = Path.Combine(folder, "resource", "foreign-link");
            Directory.CreateSymbolicLink(link, Path.Combine(fixture.Root, "resource"));
            await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() => workspace.DeleteAsync("Delete (2)", hash, 2));
            Program.Check(bin.Calls == 0 && File.ReadAllText(Path.Combine(fixture.Root, "resource", "global.txt")) == "global data",
                "Nested links are refused without traversing or deleting their targets");
            Directory.Delete(link);
            before = Snapshot(folder);
            bin.FailBefore = true;
            var failure = await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() => workspace.DeleteAsync("Delete (2)", hash, 2));
            Program.Check(failure.Result.Outcome == MutationOutcomeEnum.RecoveryRequired && before.SequenceEqual(Snapshot(folder)),
                "Trash refusal preserves the complete game and reports uncertainty without permanent deletion");
            bin.FailBefore = false;
            var result = await workspace.DeleteAsync("Delete (2)", hash, 2);
            Program.Check(result.Outcome == MutationOutcomeEnum.Committed && Directory.Exists(folder) == false,
                "Successful guarded deletion removes only the selected project from the workspace");
            Program.Check(before.SequenceEqual(Snapshot(bin.LastDestination!)), "The provider receives the entire recoverable game with all checkpoints and local resources");
            Program.Check(keep.SequenceEqual(Snapshot(Path.Combine(fixture.Root, "games", "Keep")))
                && File.ReadAllText(Path.Combine(fixture.Root, "resource", "global.txt")) == "global data"
                && File.ReadAllText(Path.Combine(fixture.Root, "browser-data", "cookies.fixture")) == "private test sign-ins",
                "Other game bytes, shared resources and browser profile fixtures are untouched");
            bin.FailAfter = true;
            hash = ContentIdentity.Hash((await fixture.Storage.ReadGameAsync("Keep"))!);
            var warning = await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() => workspace.DeleteAsync("Keep", hash, 0));
            Program.Check(warning.Result.Outcome == MutationOutcomeEnum.CommittedWithWarning
                && Directory.Exists(Path.Combine(fixture.Root, "games", "Keep")) == false,
                "An acknowledged recycle followed by failure is reported as committed with warning, never retried destructively");

            await fixture.Workspace.CreateAsync("Permanent", fixture.Game);

            await fixture.Workspace.CreateAsync("Other", fixture.Game);
            hash = ContentIdentity.Hash((await fixture.Storage.ReadGameAsync("Permanent"))!);
            var permanentFolder = Path.Combine(fixture.Root, "games", "Permanent");
            Directory.CreateDirectory(Path.Combine(permanentFolder, "checkpoint", "one"));
            var permanentWorkspace = new ProjectWorkspace(new FileWorkspaceStorage(fixture.Root), new EngineIdentitySource());
            var permanentBefore = Snapshot(permanentFolder);
            await WorkspaceFixture.ExpectAsync<IOException>(() => permanentWorkspace.DeletePermanentlyAsync("Permanent", new string('0', 64), 1));

            await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() => permanentWorkspace.DeletePermanentlyAsync("Permanent", hash, 0));
            Program.Check(permanentBefore.SequenceEqual(Snapshot(permanentFolder)), "Explicit permanent deletion still refuses changed source and checkpoint counts");
            var permanentLink = Path.Combine(permanentFolder, "foreign");
            Directory.CreateSymbolicLink(permanentLink, Path.Combine(fixture.Root, "resource"));
            await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() => permanentWorkspace.DeletePermanentlyAsync("Permanent", hash, 1));
            Program.Check(File.ReadAllText(Path.Combine(fixture.Root, "resource", "global.txt")) == "global data", "Permanent deletion never follows a nested link outside the game");
            Directory.Delete(permanentLink);
            using (var opened = await fixture.Workspace.OpenAsync("Permanent"))
            {
                await WorkspaceFixture.ExpectAsync<WorkspaceProjectInUseException>(() => permanentWorkspace.DeletePermanentlyAsync("Permanent", hash, 1));

                await opened.CloseAsync();
            }
            using (var cancel = new CancellationTokenSource())
            {
                cancel.Cancel();
                await WorkspaceFixture.ExpectAsync<OperationCanceledException>(() => permanentWorkspace.DeletePermanentlyAsync("Permanent", hash, 1, cancel.Token));
            }
            var otherBefore = Snapshot(Path.Combine(fixture.Root, "games", "Other"));
            var permanentResult = await permanentWorkspace.DeletePermanentlyAsync("Permanent", hash, 1);
            Program.Check(permanentResult.Outcome == MutationOutcomeEnum.Committed && Directory.Exists(permanentFolder) == false,
                "Explicit permanent deletion works without a Trash provider after independent admission");
            Program.Check(otherBefore.SequenceEqual(Snapshot(Path.Combine(fixture.Root, "games", "Other")))
                && File.ReadAllText(Path.Combine(fixture.Root, "resource", "global.txt")) == "global data"
                && File.ReadAllText(Path.Combine(fixture.Root, "browser-data", "cookies.fixture")) == "private test sign-ins",
                "Permanent deletion preserves neighbouring projects, global resources and browser profiles");
            await fixture.Workspace.CreateAsync("Locked", fixture.Game);
            hash = ContentIdentity.Hash((await fixture.Storage.ReadGameAsync("Locked"))!);
            var lockedFolder = Path.Combine(fixture.Root, "games", "Locked");
            var lockedFile = Path.Combine(lockedFolder, "locked.fixture");
            File.WriteAllText(lockedFile, "locked data");
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                using var handle = new FileStream(lockedFile, FileMode.Open, FileAccess.Read, FileShare.None);
                var partial = await WorkspaceFixture.ExpectAsync<WorkspaceMutationException>(() => permanentWorkspace.DeletePermanentlyAsync("Locked", hash, 0));
                Program.Check(partial.Result.Outcome == MutationOutcomeEnum.RecoveryRequired && Directory.Exists(lockedFolder),
                    "A partial permanent-delete failure is reported honestly as recovery required");
            }

        }

        private static string[] Snapshot(string folder)
            => Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => Path.GetRelativePath(folder, path) + ":" + ContentIdentity.Hash(File.ReadAllBytes(path))).ToArray();

        private sealed class TestBin : IWorkspaceRecycleBin
        {
            private readonly string _root;
            public int Calls { get; private set; }
            public string? LastDestination { get; private set; }
            public bool FailBefore { get; set; }
            public bool FailAfter { get; set; }

            internal TestBin(string root)
            {
                _root = root
                    ?? throw new ArgumentNullException(nameof(root));
            }

            public void Recycle(string folder)
            {
                Calls++;
                if (FailBefore)
                    throw new IOException(
                        "Injected Trash unavailable.");
                Directory.CreateDirectory(_root);
                LastDestination = Path.Combine(_root, Guid.NewGuid().ToString("N"));
                Directory.Move(folder, LastDestination);
                if (FailAfter)
                    throw new IOException(
                        "Injected warning after recycle.");
            }
        }
    }
}
