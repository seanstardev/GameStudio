using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace GameStudio.History.Test
{
    internal static class FolderChecks
    {
        private static readonly byte[] Initial = Fixtures.Text("initial image");
        private static readonly byte[] One = Fixtures.Text("first image");
        private static readonly byte[] Two = Fixtures.Text("second image");
        private static readonly byte[] Branch = Fixtures.Text("branch image");

        internal static void Run(string root)
        {
            foreach (var damage in new[] { "payload", "delta", "name", "missing", "branch", "status", "game" })
                DamagedRedo(root, damage);
        }

        private static void DamagedRedo(string root, string damage)
        {
            var directory = Path.Combine(root, "redo-" + damage);
            var storage = HistoryFileStorage.Create(directory, Initial, "test-game");
            var session = new HistorySession(storage);
            session.Initialize("test-game");
            session.Commit(Fixtures.Change("diff-a", null, Initial, One), DateTimeOffset.UtcNow);
            session.Commit(Fixtures.Change("diff-b", "diff-a", One, Two), DateTimeOffset.UtcNow);
            session.Commit(Fixtures.Change("diff-c", "diff-b", Two, Branch), DateTimeOffset.UtcNow);
            session.UndoThrough("diff-a", DateTimeOffset.UtcNow);
            var path = Path.Combine(directory, "state/redo/diff-b.xml");

            if (damage == "missing")
                File.Delete(path);
            else if (damage == "name")
                File.Move(path, Path.Combine(directory, "state/redo/wrong-name.xml"));
            else if (damage == "delta")
            {
                using var input = File.OpenRead(path);
                var original = HistoryXml.Read(input);
                input.Dispose();

                var corrupt = new HistoryChangeDto(original.Metadata, original.CopyOriginalPatch(), original.Undo,
                    new HistoryPayloadDto("vcdiff", new byte[] { 0, 1, 2 }), original.CopyLegacyExtras());

                File.WriteAllBytes(path, HistoryXml.Write(corrupt));
            }
            else if (damage == "branch")
            {
                var alternative = Fixtures.Change("diff-alternative", "diff-a", One, Branch);
                var xml = XDocument.Load(new MemoryStream(HistoryXml.Write(alternative)));
                xml.Root!.Element("Metadata")!.SetAttributeValue("state", "undone");
                File.WriteAllText(Path.Combine(directory, "state/redo/diff-alternative.xml"), xml.ToString());
            }
            else
            {
                var bytes = File.ReadAllBytes(path);
                var xml = System.Xml.Linq.XDocument.Load(new MemoryStream(bytes));
                if (damage == "payload")
                    xml.Root!.Element("Redo")!.SetAttributeValue("sha256", new string('0', 64));
                else if (damage == "status")
                    xml.Root!.Element("Metadata")!.SetAttributeValue("state", "applied");
                else
                    xml.Root!.Element("Metadata")!.SetAttributeValue("gameId", "other-game");

                File.WriteAllText(path, xml.ToString());
            }

            var rows = new HistorySession(storage).List();
            TestAssert.True(rows.Select(row => row.Id).SequenceEqual(new[] { "diff-a" }), "Redo cleanup failed to retain the exact valid prefix.");
            TestAssert.Bytes(Initial, File.ReadAllBytes(Path.Combine(directory, "game.html")));
            TestAssert.True(File.Exists(Path.Combine(directory, "state/redo/wrong-name.xml")) == false, "Misnamed Redo was not removed.");
            session.RedoThrough("diff-a", DateTimeOffset.UtcNow);
            TestAssert.Bytes(One, File.ReadAllBytes(Path.Combine(directory, "game.html")));
        }
    }
}
