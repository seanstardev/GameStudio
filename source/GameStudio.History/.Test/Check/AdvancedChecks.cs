using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml.Linq;

namespace GameStudio.History.Test
{
    internal static class AdvancedChecks
    {
        internal static void Run(string root)
        {
            var before = Fixtures.Text("before data");
            var after = Fixtures.Text("after different data");
            var change = Fixtures.Change("diff-test", null, before, after);
            var source = Fixtures.Text(new string('x', 4 * 1024 * 1024));
            var large = new HistoryChangeDto(change.Metadata, source, change.Undo, change.Redo);
            var largeXml = HistoryXml.Write(large);
            using var budget = new ReadBudgetStream(largeXml, 16384);
            TestAssert.True(HistoryXml.ReadMetadata(budget).Id == "diff-test", "Metadata read failed.");
            TestAssert.True(budget.ReadBytes < 16384 && budget.CanRead, "Metadata read payload or closed borrowed stream.");
            TestAssert.Bytes(source, HistoryXml.Read(new MemoryStream(largeXml)).CopyOriginalPatch());
            var xml = XDocument.Parse(Encoding.UTF8.GetString(HistoryXml.Write(change)));
            xml.Root!.Element("Undo")!.SetAttributeValue("codecVersion", "99");
            TestAssert.Reject(() => HistoryXml.Read(new MemoryStream(Fixtures.Text(xml.ToString()))));
            xml = XDocument.Parse(Encoding.UTF8.GetString(HistoryXml.Write(change)));
            xml.Root!.Element("Metadata")!.Add(new XElement("Unexpected"));
            TestAssert.Reject(() => HistoryXml.Read(new MemoryStream(Fixtures.Text(xml.ToString()))));
            var corrupt = new HistoryChangeDto(change.Metadata, change.CopyOriginalPatch(), new HistoryPayloadDto("vcdiff", new byte[] { 0, 1, 2 }), change.Redo);
            TestAssert.Reject(() => corrupt.UndoGame(after));
            var trailing = change.Redo.CopyBytes().Concat(new byte[] { 0 }).ToArray();
            var withTrailing = new HistoryChangeDto(change.Metadata, change.CopyOriginalPatch(), change.Undo, new HistoryPayloadDto("vcdiff", trailing));
            // Upstream consumes this trailing padding without error; our exact result identity remains mandatory.
            TestAssert.Bytes(after, withTrailing.RedoGame(before));
            var rootPath = Path.Combine(root, "preflight");
            var store = HistoryFileStorage.Create(rootPath, before, "test-game");
            var session = new HistorySession(store);
            session.Initialize("test-game");
            session.Commit(Fixtures.Change("diff-a", null, before, after), DateTimeOffset.UtcNow);
            var last = Fixtures.Text("last version");
            session.Commit(Fixtures.Change("diff-b", "diff-a", after, last), DateTimeOffset.UtcNow);
            var recordPath = Path.Combine(rootPath, "state/applied/diff-a.xml");
            var good = File.ReadAllBytes(recordPath);
            var savedState = File.ReadAllBytes(Path.Combine(rootPath, "state/applied/diff-b.xml"));
            var record = HistoryXml.Read(new MemoryStream(good));
            var bad = new HistoryChangeDto(record.Metadata, record.CopyOriginalPatch(), corrupt.Undo, record.Redo);
            File.WriteAllBytes(recordPath, HistoryXml.Write(bad));
            TestAssert.Reject(() => session.UndoThrough("diff-a", DateTimeOffset.UtcNow));
            TestAssert.Bytes(last, File.ReadAllBytes(Path.Combine(rootPath, "game.html")));
            TestAssert.Bytes(savedState, File.ReadAllBytes(Path.Combine(rootPath, "state/applied/diff-b.xml")));
            TestAssert.True(Directory.Exists(Path.Combine(rootPath, "state/redo")) == false, "Failed preflight moved a record.");
            TestAssert.True(File.Exists(Path.Combine(rootPath, "state/transition.xml")) == false, "Preflight published pending state.");
            File.WriteAllBytes(recordPath, good);
            File.WriteAllBytes(recordPath + "." + new string('a', 32) + ".tmp", new byte[] { 1, 2 });
            TestAssert.True(session.List().Count == 2, "Interrupted atomic temporary blocks history.");

            using (var lease = store.Acquire())
            {
                using var cancelled = new CancellationTokenSource();
                cancelled.CancelAfter(100);
                var rejected = false;

                try
                {
                    new HistoryFileStorage(rootPath, "test-game").Acquire(cancelled.Token).Dispose();
                }
                catch (OperationCanceledException)
                {
                    rejected = true;
                }

                TestAssert.True(rejected, "Cancelled acquisition was admitted.");
            }

            session.UndoThrough("diff-a", DateTimeOffset.UtcNow);
            TestAssert.Bytes(before, File.ReadAllBytes(Path.Combine(rootPath, "game.html")));
        }
    }
}
