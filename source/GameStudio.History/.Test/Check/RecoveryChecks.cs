using System;
using System.IO;

namespace GameStudio.History.Test
{
    internal static class RecoveryChecks
    {
        internal static void Run(string root)
        {
            foreach (var operation in new[] { "commit", "undo", "redo" })
            {
                foreach (var beforeWrite in new[] { false, true })
                {
                    var maximum = 7;

                    for (var stop = 1; stop <= maximum; stop++)
                        Attempt(root, operation, beforeWrite, stop, false);
                }
            }

            Attempt(root, "commit", false, 3, true);
        }

        private static void Attempt(string root, string operation, bool beforeWrite, int stop, bool external)
        {
            var directory = Path.Combine(root, Guid.NewGuid().ToString("N"));
            var before = Fixtures.Text("<html>original</html>");
            var after = Fixtures.Text("<html>updated content</html>");
            var store = HistoryFileStorage.Create(directory, before, "test-game");
            var setup = new HistorySession(store);
            var time = DateTimeOffset.UtcNow;
            setup.Initialize("test-game");
            var change = Fixtures.Change("diff-a", null, before, after);

            if (operation != "commit")
                setup.Commit(change, time);
            if (operation == "redo")
                setup.UndoThrough("diff-a", time);

            var failing = new FaultStorage(store) { StopAfter = stop, BeforeWrite = beforeWrite };
            var session = new HistorySession(failing);

            try
            {
                if (operation == "commit")
                    session.Commit(change, time);
                else if (operation == "undo")
                    session.UndoThrough("diff-a", time);
                else
                    session.RedoThrough("diff-a", time);
            }
            catch (IOException) { }

            TestAssert.True(failing.Writes >= stop, "Intended failure boundary was not reached.");

            if (external)
            {
                var unexpected = Fixtures.Text("<html>external edit</html>");
                File.WriteAllBytes(Path.Combine(directory, "game.html"), unexpected);
                TestAssert.Reject(() => new HistorySession(store).Recover());
                TestAssert.Bytes(unexpected, File.ReadAllBytes(Path.Combine(directory, "game.html")));

                return;
            }

            session = new HistorySession(new HistoryFileStorage(directory, "test-game"));
            session.Recover();
            TestAssert.True(session.Recover() == false, "Recovery was not idempotent.");
            var actual = File.ReadAllBytes(Path.Combine(directory, "game.html"));
            var entries = session.List();
            var applied = entries.Count > 0 && entries[0].State == "applied";

            var expected = applied
                ? after
                : before;

            TestAssert.Bytes(expected, actual);

            if (entries.Count == 0)
            {
                TestAssert.True(session.Commit(change, time), "Prepared-orphan retry failed.");
                TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            }
            else if (applied)
            {
                session.UndoThrough("diff-a", time);
                TestAssert.Bytes(before, File.ReadAllBytes(Path.Combine(directory, "game.html")));
                session.RedoThrough("diff-a", time);
                TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            }
            else
            {
                session.RedoThrough("diff-a", time);
                TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            }
        }
    }
}
