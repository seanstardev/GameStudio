using System;
using System.IO;
using System.Linq;

namespace GameStudio.History.Test
{
    internal static class AbandonedRedoChecks
    {
        private static readonly byte[] Initial = Fixtures.Text("original");
        private static readonly byte[] One = Fixtures.Text("first");
        private static readonly byte[] Two = Fixtures.Text("second");
        private static readonly byte[] Three = Fixtures.Text("third");
        private static readonly byte[] Replacement = Fixtures.Text("new branch");

        internal static void Run(string root)
        {
            var probe = Setup(Path.Combine(root, "branch-probe"));
            var counter = new FaultStorage(probe) { StopAfter = int.MaxValue };
            var change = Fixtures.Change("diff-new", "diff-a", One, Replacement);
            new HistorySession(counter).Commit(change, DateTimeOffset.UtcNow);

            foreach (var before in new[] { false, true })
            for (var stop = 1; stop <= counter.Writes; stop++)
                Interrupted(root, before, stop);
        }

        private static HistoryFileStorage Setup(string directory)
        {
            var storage = HistoryFileStorage.Create(directory, Initial, "test-game");
            var session = new HistorySession(storage);
            session.Initialize("test-game");
            session.Commit(Fixtures.Change("diff-a", null, Initial, One), DateTimeOffset.UtcNow);
            session.Commit(Fixtures.Change("diff-b", "diff-a", One, Two), DateTimeOffset.UtcNow);
            session.Commit(Fixtures.Change("diff-c", "diff-b", Two, Three), DateTimeOffset.UtcNow);
            session.UndoThrough("diff-b", DateTimeOffset.UtcNow);

            return storage;
        }

        private static void Interrupted(string root, bool before, int stop)
        {
            var directory = Path.Combine(root, "branch-" + before + "-" + stop);
            var storage = Setup(directory);
            var oldB = File.ReadAllBytes(Path.Combine(directory, "state/redo/diff-b.xml"));
            var oldC = File.ReadAllBytes(Path.Combine(directory, "state/redo/diff-c.xml"));
            var change = Fixtures.Change("diff-new", "diff-a", One, Replacement);
            var fault = new FaultStorage(storage) { StopAfter = stop, BeforeWrite = before };
            var time = DateTimeOffset.UtcNow;

            try
            {
                new HistorySession(fault).Commit(change, time);
            }
            catch (IOException) { }

            TestAssert.True(fault.Writes == stop, "Measured branch-deletion failure boundary was not reached.");

            var admitted = before
                ? stop > 3
                : stop >= 3;

            var session = new HistorySession(new HistoryFileStorage(directory, "test-game"));
            session.Recover();
            TestAssert.True(session.Recover() == false, "Branch deletion recovery must be idempotent.");

            if (admitted == false)
            {
                TestAssert.Bytes(One, File.ReadAllBytes(Path.Combine(directory, "game.html")));
                TestAssert.Bytes(oldB, File.ReadAllBytes(Path.Combine(directory, "state/redo/diff-b.xml")));
                TestAssert.Bytes(oldC, File.ReadAllBytes(Path.Combine(directory, "state/redo/diff-c.xml")));
                TestAssert.True(session.List().Count(row => row.State == "undone") == 2,
                    "Unadmitted failures must preserve the exact Redo continuation.");
                session.Commit(change, time);
            }

            TestAssert.Bytes(Replacement, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            TestAssert.True(session.List().Select(row => row.Id).SequenceEqual(new[] { "diff-new", "diff-a" }),
                "New branch must contain only its applied ancestry.");
            TestAssert.True(File.Exists(Path.Combine(directory, "state/redo/diff-b.xml")) == false
                && File.Exists(Path.Combine(directory, "state/redo/diff-c.xml")) == false,
                "Every abandoned Redo file must be deleted.");
            TestAssert.True(Directory.Exists(Path.Combine(directory, "history/retained")) == false
                && Directory.Exists(Path.Combine(directory, "history/cleared")) == false,
                "Successful branch commit must not create an archive directory.");
            TestAssert.True(File.Exists(Path.Combine(directory, "state/transition.xml")) == false
                && File.Exists(Path.Combine(directory, "state/stage.xml")) == false,
                "Completed branch deletion must remove temporary recovery evidence.");
            session.UndoThrough("diff-new", time);
            TestAssert.Bytes(One, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            session.RedoThrough("diff-new", time);
            TestAssert.Bytes(Replacement, File.ReadAllBytes(Path.Combine(directory, "game.html")));
        }
    }
}
