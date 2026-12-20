using System;
using System.IO;
using System.Xml.Linq;

namespace GameStudio.History.Test
{
    internal static class PendingCorruptionChecks
    {
        private static void ReadableRecovery(string root)
        {
            var directory = Path.Combine(root, "readable-transition");
            var before = Fixtures.Text("before");
            var after = Fixtures.Text("after");
            var storage = HistoryFileStorage.Create(directory, before, "test-game");
            new HistorySession(storage).Initialize("test-game");
            var fault = new FaultStorage(storage) { StopAfter = 3 };

            try
            {
                new HistorySession(fault).Commit(Fixtures.Change("diff-formatted", null, before, after), DateTimeOffset.UtcNow);
            }
            catch (IOException) { }

            var path = Path.Combine(directory, "state/transition.xml");
            var text = File.ReadAllText(path);
            TestAssert.True(text.Replace("\r\n", "\n").Contains("\n  <"), "Recovery XML is not indented.");
            File.WriteAllText(path, XDocument.Parse(text).ToString(SaveOptions.DisableFormatting));
            new HistorySession(storage).Recover();
            TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            TestAssert.True(File.Exists(path) == false, "Compact recovery compatibility left transition evidence behind.");
        }

        internal static void Run(string root)
        {
            ReadableRecovery(root);

            foreach (var damaged in new[] { "record", "stage", "pending" })
            {
                var directory = Path.Combine(root, "corrupt-" + damaged);
                var before = Fixtures.Text("<html>before</html>");
                var after = Fixtures.Text("<html>after</html>");
                var store = HistoryFileStorage.Create(directory, before, "test-game");
                var session = new HistorySession(store);
                session.Initialize("test-game");
                var fault = new FaultStorage(store) { StopAfter = 3 };

                try
                {
                    new HistorySession(fault).Commit(Fixtures.Change("diff-a", null, before, after), DateTimeOffset.UtcNow);
                }
                catch (IOException) { }

                var rootFile = damaged == "stage"
                    ? "stage"
                    : "transition";

                var path = damaged == "record"
                    ? Path.Combine(directory, "state/applied/diff-a.xml")
                    : Path.Combine(directory, "state/" + rootFile + ".xml");

                var bytes = File.ReadAllBytes(path);
                bytes[bytes.Length / 2] ^= 0x10;
                File.WriteAllBytes(path, bytes);
                TestAssert.Reject(() => new HistorySession(new HistoryFileStorage(directory, "test-game")).Recover());
                TestAssert.Bytes(before, File.ReadAllBytes(Path.Combine(directory, "game.html")));
                TestAssert.True(File.Exists(Path.Combine(directory, "state/transition.xml")), "Recovery evidence was removed.");
            }
        }
    }
}

