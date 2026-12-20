using System;
using System.IO;
using System.Linq;

namespace GameStudio.History.Test
{
    internal static class CommitPlanChecks
    {
        internal static void Run(string root)
        {
            var before = Fixtures.Text("before verified save");
            var after = Fixtures.Text("after verified save");

            foreach (var faultBefore in new[] { false, true })
            {
                for (var boundary = 1; boundary <= 7; boundary++)
                {
                    var directory = Path.Combine(root, "plan-" + faultBefore + "-" + boundary);
                    var storage = HistoryFileStorage.Create(directory, before, "test-game");
                    new HistorySession(storage).Initialize("test-game");
                    var faults = new FaultStorage(storage) { StopAfter = boundary, BeforeWrite = faultBefore };

                    try
                    {
                        using var plan = new HistorySession(faults).PrepareCommit();
                        plan.Stage(Fixtures.Change("diff-plan", null, before, after), DateTimeOffset.UtcNow);
                        TestAssert.Bytes(before, File.ReadAllBytes(Path.Combine(directory, "game.html")));
                        plan.Complete();
                    }
                    catch (IOException)
                    {
                    }

                    var resumed = new HistorySession(storage);
                    resumed.Recover();
                    var current = File.ReadAllBytes(Path.Combine(directory, "game.html"));

                    if (current.SequenceEqual(after))
                    {
                        TestAssert.True(resumed.List().Count == 1, "Accepted plan duplicated History during recovery.");
                        resumed.UndoThrough("diff-plan", DateTimeOffset.UtcNow);
                        TestAssert.Bytes(before, File.ReadAllBytes(Path.Combine(directory, "game.html")));
                        resumed.RedoThrough("diff-plan", DateTimeOffset.UtcNow);
                        TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(directory, "game.html")));
                    }
                    else
                    {
                        TestAssert.Bytes(before, current);

                        using var retry = resumed.PrepareCommit();
                        retry.Stage(Fixtures.Change("diff-plan", null, before, after), DateTimeOffset.UtcNow);
                        retry.Complete();
                        TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(directory, "game.html")));
                    }

                    TestAssert.True(resumed.Recover() == false, "Plan recovery was not idempotent.");
                }
            }

            foreach (var file in new[] { "state/base.html", "state/stage.xml", "state/transition.xml", "state/applied/diff-plan.xml", "game.html" })
            {
                var directory = Path.Combine(root, "plan-tamper-" + file.Replace('/', '-'));
                var storage = HistoryFileStorage.Create(directory, before, "test-game");
                var session = new HistorySession(storage);
                session.Initialize("test-game");
                using var plan = session.PrepareCommit();
                plan.Stage(Fixtures.Change("diff-plan", null, before, after), DateTimeOffset.UtcNow);
                var path = Path.Combine(directory, file);
                var original = File.ReadAllBytes(path);
                var modified = original.ToArray();
                modified[modified.Length / 2] ^= 1;
                var timestamp = File.GetLastWriteTimeUtc(path);
                File.WriteAllBytes(path, modified);
                File.SetLastWriteTimeUtc(path, timestamp);

                TestAssert.Reject(plan.Complete);
                TestAssert.Bytes(modified, File.ReadAllBytes(path));
                TestAssert.True(File.Exists(Path.Combine(directory, "state/transition.xml")),
                    "Tampering must preserve accepted recovery evidence.");
            }

            var conflict = Path.Combine(root, "plan-before-admission");
            var conflictStorage = HistoryFileStorage.Create(conflict, before, "test-game");
            var conflictSession = new HistorySession(conflictStorage);
            conflictSession.Initialize("test-game");
            using var stale = conflictSession.PrepareCommit();
            File.WriteAllBytes(Path.Combine(conflict, "game.html"), Fixtures.Text("same length changed!!"));

            TestAssert.Reject(() => stale.Stage(Fixtures.Change("diff-stale", null, before, after), DateTimeOffset.UtcNow));
            TestAssert.True(File.Exists(Path.Combine(conflict, "state/transition.xml")) == false,
                "Stale source must reject before durable acceptance.");
        }
    }
}
