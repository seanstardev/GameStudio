using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace GameStudio.History.Test
{
    internal static class StagedCommitChecks
    {
        internal static void Run(string root)
        {
            var directory = Path.Combine(root, "staged-receipt");
            var before = Fixtures.Text("before staged save");
            var after = Fixtures.Text("after staged save");
            var storage = HistoryFileStorage.Create(directory, before, "test-game");
            var session = new HistorySession(storage);
            session.Initialize("test-game");
            var change = Fixtures.Change("diff-accepted", null, before, after);

            TestAssert.True(session.StageCommit(change, DateTimeOffset.UtcNow), "StageCommit did not publish durable acceptance evidence.");
            TestAssert.Bytes(before, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            var pending = XDocument.Load(Path.Combine(directory, "state/transition.xml")).Root!;
            TestAssert.True(pending.Name == "HistoryStep" && (string?)pending.Attribute("schemaVersion") == "1",
                "A scoped receipt must be distinguishable from a full folder manifest.");
            TestAssert.True(File.Exists(Path.Combine(directory, "state/stage.xml")), "Staged final History XML is missing.");
            var resumed = new HistorySession(new HistoryFileStorage(directory, "test-game"));

            TestAssert.True(resumed.Recover(), "Reopened staged acceptance did not recover.");
            TestAssert.True(resumed.Recover() == false && resumed.List().Single().Id == "diff-accepted", "Recovery duplicated the accepted save.");
            TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            TestAssert.True(resumed.Commit(change, DateTimeOffset.UtcNow) == false, "A repeated accepted operation created another change.");
            resumed.UndoThrough("diff-accepted", DateTimeOffset.UtcNow);
            TestAssert.Bytes(before, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            resumed.RedoThrough("diff-accepted", DateTimeOffset.UtcNow);
            TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            TestAssert.True(File.Exists(Path.Combine(directory, "state/stage.xml")) == false
                && File.Exists(Path.Combine(directory, "state/transition.xml")) == false,
                "Completed acceptance left temporary recovery files.");

            var conflictDirectory = Path.Combine(root, "staged-external-edit");
            var conflictStorage = HistoryFileStorage.Create(conflictDirectory, before, "test-game");
            var conflicted = new HistorySession(conflictStorage);
            conflicted.Initialize("test-game");
            conflicted.StageCommit(change, DateTimeOffset.UtcNow);
            var unexpected = Fixtures.Text("unexpected external edit");
            File.WriteAllBytes(Path.Combine(conflictDirectory, "game.html"), unexpected);

            TestAssert.Reject(() => new HistorySession(conflictStorage).Recover());
            TestAssert.Bytes(unexpected, File.ReadAllBytes(Path.Combine(conflictDirectory, "game.html")));
            TestAssert.True(File.Exists(Path.Combine(conflictDirectory, "state/transition.xml")), "External conflict deleted accepted recovery evidence.");
        }
    }
}
