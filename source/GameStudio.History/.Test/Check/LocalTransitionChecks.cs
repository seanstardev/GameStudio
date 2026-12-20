using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace GameStudio.History.Test
{
    internal static class LocalTransitionChecks
    {
        internal static void Run(string root)
        {
            var directory = Path.Combine(root, "local-transitions");
            var a = Fixtures.Text("state A");
            var b = Fixtures.Text("state B");
            var storage = HistoryFileStorage.Create(directory, a, "test-game");
            var tracked = new FaultStorage(storage);
            var session = new HistorySession(tracked, new HistoryWorkingSet());
            var now = DateTimeOffset.UtcNow;
            session.Initialize("test-game");
            session.Commit(Fixtures.Change("diff-a", null, a, b), now);
            session.Commit(Fixtures.Change("diff-b", "diff-a", b, a), now);

            // A repeated game hash cannot identify the current position. No warm operation may open the oldest XML.
            tracked.BeforeRead = path =>
            {
                if (path.EndsWith("/diff-a.xml", StringComparison.Ordinal) || path == "list")
                    throw new InvalidOperationException(
                        "Unrelated History read during a local transition.");
            };

            using (var plan = session.PrepareCommit())
            {
                plan.Stage(Fixtures.Change("diff-c", "diff-b", a, b), now);
                plan.Complete();
            }

            TestAssert.True(session.List().First().Id == "diff-c", "Warm History did not advance.");
            TestAssert.True(session.UndoThrough("diff-b", now) == 2, "Local Undo range missed a step.");
            TestAssert.True(session.RedoThrough("diff-c", now) == 2, "Local Redo range missed a step.");
            session.UndoThrough("diff-c", now);
            session.StageCommit(Fixtures.Change("diff-d", "diff-b", a, b), now);
            var pending = XDocument.Load(Path.Combine(directory, "state/transition.xml")).Root!;
            TestAssert.True(pending.ToString().Contains("diff-a.xml") == false, "An unrelated record entered the step manifest.");

            var reopened = new HistorySession(storage);
            TestAssert.True(reopened.Recover(), "Interrupted branch did not recover.");
            TestAssert.True(reopened.List().Select(row => row.Id).SequenceEqual(new[] { "diff-d", "diff-b", "diff-a" }),
                "Recovery lost the older prefix or retained abandoned Redo.");
            TestAssert.Bytes(b, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            reopened.UndoThrough("diff-a", now);
            TestAssert.Bytes(a, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            LegacyRecovery(root);
        }

        private static void LegacyRecovery(string root)
        {
            var directory = Path.Combine(root, "legacy-manifest");
            var a = Fixtures.Text("original");
            var b = Fixtures.Text("updated");
            var storage = HistoryFileStorage.Create(directory, a, "test-game");
            var session = new HistorySession(storage);
            session.Initialize("test-game");
            session.StageCommit(Fixtures.Change("diff-old", null, a, b), DateTimeOffset.UtcNow);

            // With one record the scoped and full layouts coincide. Recreate the previous signed envelope.
            var path = Path.Combine(directory, "state/transition.xml");
            var pending = XDocument.Load(path).Root!;
            pending.Name = "FolderPending";
            pending.Attribute("integrity")!.Remove();
            var hash = HistoryIdentity.Sha256(Encoding.UTF8.GetBytes(pending.ToString(SaveOptions.DisableFormatting)));
            pending.Add(new XAttribute("integrity", hash));
            File.WriteAllText(path, pending.ToString());
            TestAssert.True(new HistorySession(storage).Recover(), "Legacy folder manifest did not recover.");
            TestAssert.Bytes(b, File.ReadAllBytes(Path.Combine(directory, "game.html")));
        }
    }
}
