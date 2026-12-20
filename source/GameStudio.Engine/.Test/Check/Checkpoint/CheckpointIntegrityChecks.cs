using System;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using System.Xml.Linq;
using GameStudio.Engine;
using GameStudio.History;

namespace GameStudio.EngineTests
{
    internal static class CheckpointIntegrityChecks
    {
        private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jN1sAAAAASUVORK5CYII=");

        internal static async Task RunAsync()
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("Integrity", fixture.Game);
            var root = Path.Combine(fixture.Root, "games", "Integrity");
            var transaction = new CheckpointTransaction(root);
            var missing = 0;
            void Observe(object? sender, FirstChanceExceptionEventArgs args)
            {
                if (args.Exception is FileNotFoundException or DirectoryNotFoundException)
                    missing++;
            }
            AppDomain.CurrentDomain.FirstChanceException += Observe;

            try { transaction.PathFor("checkpoint/new/deep/snap.png"); }
            finally { AppDomain.CurrentDomain.FirstChanceException -= Observe; }
            Program.Check(missing == 0, "New checkpoint paths do not throw missing-path exceptions as control flow");

            var link = Path.Combine(root, "linked");
            Directory.CreateSymbolicLink(link, Path.Combine(fixture.Root, "absent-target"));

            try { Program.Expect<UnauthorizedAccessException>(() => transaction.PathFor("linked/missing/file")); }
            finally { Directory.Delete(link); }
            File.CreateSymbolicLink(link, Path.Combine(fixture.Root, "absent-file"));

            try { Program.Expect<UnauthorizedAccessException>(() => transaction.PathFor("linked")); }
            finally { File.Delete(link); }

            using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(root)))
            {
                await session.ApplyAsync("diff-integrity", "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n");

                await session.ApplyAsync("diff-integrity-next", "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n");

                await session.CloseAsync();
            }
            var game = File.ReadAllBytes(Path.Combine(root, "game.html"));
            var store = new CheckpointStore(root);
            foreach (var history in Directory.GetFiles(Path.Combine(root, "state/applied"), "*.xml"))
            {
                var original = File.ReadAllBytes(history);
                var xml = XElement.Load(history);
                var undo = xml.Element("Undo")!;
                var invalid = new byte[] { 0, 1, 2 };
                undo.Value = Convert.ToBase64String(invalid);
                undo.SetAttributeValue("bytes", invalid.Length);
                undo.SetAttributeValue("sha256", HistoryIdentity.Sha256(invalid));
                xml.Save(history);
                // The XML envelope and payload hash are valid; only the reverse decode is invalid.
                using (var input = File.OpenRead(history))
                    HistoryXml.Read(input);
                Program.Expect<InvalidDataException>(() => store.Create("beta", "Reject invalid reverse history", Png, store.CaptureIdentity()));
                Program.Check(Directory.Exists(Path.Combine(root, "checkpoint")) == false
                    && Directory.Exists(Path.Combine(root, ".checkpoint-operation")) == false
                    && File.ReadAllBytes(Path.Combine(root, "game.html")).SequenceEqual(game),
                    "Reverse verification finishes and refuses bad Undo before any checkpoint publication");
                File.WriteAllBytes(history, original);
            }
            var checkpoint = store.Create("beta", "Valid checkpoint", Png, store.CaptureIdentity());
            var snapshot = Path.Combine(root, "checkpoint", checkpoint.Folder, "snap.png");
            File.AppendAllText(snapshot, "tampered");
            Program.Expect<InvalidDataException>(() => store.ReadPreview(checkpoint.Folder));
            File.Delete(snapshot);
            Program.Expect<FileNotFoundException>(() => store.ReadPreview(checkpoint.Folder));
            File.WriteAllBytes(snapshot, Png);
            File.AppendAllText(Path.Combine(root, "checkpoint", checkpoint.Folder, "game.html"), "tampered");
            Program.Check(store.ReadPreview(checkpoint.Folder).SequenceEqual(Png), "Display-only preview verifies its own bytes independently");
            Program.Expect<InvalidDataException>(() => store.ReadGame(checkpoint.Folder));
            Program.Expect<InvalidDataException>(() => store.ReadRecords(checkpoint.Folder));
            Program.Expect<InvalidDataException>(() => store.Restore(checkpoint.Folder));
            Program.Check(File.ReadAllBytes(Path.Combine(root, "game.html")).SequenceEqual(game),
                "Complete checkpoint validation still rejects damaged executable content without changing the game");
        }
    }
}
