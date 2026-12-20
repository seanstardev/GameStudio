using System;
using System.IO;

namespace GameStudio.History.Test
{
    internal static class RangeRecoveryChecks
    {
        internal static void Run(string root)
        {
            foreach (var stop in new[] { 5, 6, 10, 11, 15 })
            {
                var directory = Path.Combine(root, "range-" + stop);
                var initial = Fixtures.Text("<html>initial</html>");
                var one = Fixtures.Text("<html>one</html>");
                var two = Fixtures.Text("<html>two</html>");
                var three = Fixtures.Text("<html>three</html>");
                var storage = HistoryFileStorage.Create(directory, initial, "test-game");
                var session = new HistorySession(storage);
                session.Initialize("test-game");
                session.Commit(Fixtures.Change("diff-a", null, initial, one), DateTimeOffset.UtcNow);
                session.Commit(Fixtures.Change("diff-b", "diff-a", one, two), DateTimeOffset.UtcNow);
                session.Commit(Fixtures.Change("diff-c", "diff-b", two, three), DateTimeOffset.UtcNow);
                var failing = new FaultStorage(storage) { StopAfter = stop };

                try
                {
                    new HistorySession(failing).UndoThrough("diff-a", DateTimeOffset.UtcNow);
                }
                catch (IOException) { }

                TestAssert.True(failing.Writes == stop, "Range fault boundary was not reached.");
                session = new HistorySession(new HistoryFileStorage(directory, "test-game"));
                session.Recover();

                if (session.ReadPosition().CursorId != null)
                    session.UndoThrough("diff-a", DateTimeOffset.UtcNow);

                TestAssert.Bytes(initial, File.ReadAllBytes(Path.Combine(directory, "game.html")));
                TestAssert.True(session.RedoThrough("diff-c", DateTimeOffset.UtcNow) == 3, "Range redo lost entries.");
                TestAssert.Bytes(three, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            }
        }
    }
}
