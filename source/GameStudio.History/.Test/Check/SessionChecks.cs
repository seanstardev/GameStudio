using System;
using System.IO;
using System.Linq;

namespace GameStudio.History.Test
{
    internal static class SessionChecks
    {
        internal static void Run(string root)
        {
            var initial = Fixtures.Text("<html>original</html>");
            var first = Fixtures.Text("<html>first insertion</html>");
            var second = Fixtures.Text("<html>second replacement</html>");
            var third = Fixtures.Text("<html>branch</html>");
            var storage = HistoryFileStorage.Create(Path.Combine(root, "normal"), initial, "test-game");
            var session = new HistorySession(storage);
            var time = DateTimeOffset.UtcNow;
            session.Initialize("test-game");
            TestAssert.True(session.Commit(Fixtures.Change("diff-a", null, initial, first), time), "Commit failed.");
            TestAssert.True(session.Commit(Fixtures.Change("diff-b", "diff-a", first, second), time), "Commit failed.");
            TestAssert.True(session.List().Count == 2, "History listing failed.");
            TestAssert.True(session.ReadPosition().CursorId == "diff-b" && session.ReadPosition().Revision == 2, "Position lost.");
            TestAssert.True(session.UndoThrough("diff-a", time) == 2, "Undo range failed.");
            TestAssert.Bytes(initial, File.ReadAllBytes(Path.Combine(root, "normal/game.html")));
            TestAssert.True(session.RedoThrough("diff-b", time) == 2, "Redo range failed.");
            TestAssert.Bytes(second, File.ReadAllBytes(Path.Combine(root, "normal/game.html")));
            session.UndoThrough("diff-b", time);
            TestAssert.True(session.ReadChange("diff-b").Metadata.UndoneAt.HasValue
                && session.ReadChange("diff-b").Metadata.RedoneAt.HasValue, "Undo/Redo timestamps were lost.");
            session.Commit(Fixtures.Change("diff-c", "diff-a", first, third), time);
            TestAssert.True(session.List().Select(x => x.Id).SequenceEqual(new[] { "diff-c", "diff-a" }), "Branch is wrong.");
            TestAssert.Reject(() => session.ReadChange("diff-b"));
            TestAssert.True(Directory.Exists(Path.Combine(root, "normal/state/applied/retained")) == false, "Abandoned Redo was archived instead of deleted.");
            var stateBeforeInspection = session.ReadPosition();
            TestAssert.Reject(() => session.ReadImages("diff-b"));
            var oldImages = session.ReadImages("diff-a");
            TestAssert.Bytes(initial, oldImages.CopyBeforeHtml());
            TestAssert.Bytes(first, oldImages.CopyAfterHtml());
            TestAssert.Bytes(third, File.ReadAllBytes(Path.Combine(root, "normal/game.html")));
            TestAssert.True(session.ReadPosition().CursorId == stateBeforeInspection.CursorId
                && File.Exists(Path.Combine(root, "normal/state/cursor.xml")) == false, "Inspection changed folder authority.");
            TestAssert.Reject(() => session.RedoThrough("diff-b", time));
            TestAssert.True(session.Commit(Fixtures.Change("diff-c", "diff-a", first, third), time) == false, "Active record replay reapplied.");
            TestAssert.Bytes(third, File.ReadAllBytes(Path.Combine(root, "normal/game.html")));
            TestAssert.Reject(() => session.Commit(Fixtures.Change("diff-c", "diff-a", first, second), time));
            TestAssert.Reject(() => session.Commit(Fixtures.Change("diff-wrong", null, initial, third), time));
            TestAssert.Reject(() => HistoryFileStorage.Create(Path.Combine(root, "normal"), initial, "test-game"));
            TestAssert.Reject(() => new HistoryFileStorage(root, "test-game"));

            using (var lease = storage.Acquire())
            {
                TestAssert.Reject(() => lease.OpenRead("../escape"));
                TestAssert.Reject(() => lease.OpenRead("history/con.xml"));
                TestAssert.Reject(() => lease.Replace("game.html", first, new string('0', 64)));
                TestAssert.Reject(() => lease.Delete("game.html", HistoryIdentity.Sha256(third)));
            }

            TestAssert.Bytes(third, File.ReadAllBytes(Path.Combine(root, "normal/game.html")));
            File.WriteAllBytes(Path.Combine(root, "normal/game.html"), initial);
            TestAssert.Reject(() => session.Commit(Fixtures.Change("diff-c", "diff-a", first, third), time));
            TestAssert.Bytes(initial, File.ReadAllBytes(Path.Combine(root, "normal/game.html")));
            var independent = session.ReadImagesFromBaseline("diff-a");
            TestAssert.Bytes(initial, independent.CopyBeforeHtml());
            TestAssert.Bytes(first, independent.CopyAfterHtml());
            TestAssert.Bytes(initial, File.ReadAllBytes(Path.Combine(root, "normal/game.html")));
        }
    }
}
