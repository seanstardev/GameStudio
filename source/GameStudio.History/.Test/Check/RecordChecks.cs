using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace GameStudio.History.Test
{
    internal static class RecordChecks
    {
        internal static void Run()
        {
            var before = Fixtures.Text("<html>\r\n  old text \u00e9\r\n</html>");
            var after = Fixtures.Text("<html>\nnew inserted text \u00e9\n</html>");

            foreach (var format in new[] { "v4a", "aider", "future-format", "unknown", "none" })
            {
                var change = Fixtures.Change("diff-1", null, before, after, format);
                var encoded = HistoryXml.Write(change);
                using var input = new MemoryStream(encoded);
                var restored = HistoryXml.Read(input);
                TestAssert.Bytes(before, restored.UndoGame(after));
                TestAssert.Bytes(after, restored.RedoGame(before));
                TestAssert.Bytes(change.CopyOriginalPatch(), restored.CopyOriginalPatch());
                TestAssert.True(restored.Metadata.SourceFormat == format, "Format lost.");
                TestAssert.True(restored.Metadata.Agent?.Id == "agent-123", "Agent lost.");
                TestAssert.True(restored.Metadata.Operations[0].Uid == "uid-123", "Operation UID lost.");
                var copy = restored.CopyOriginalPatch();
                copy[0] ^= 1;
                TestAssert.Bytes(change.CopyOriginalPatch(), restored.CopyOriginalPatch());
                TestAssert.Reject(() => restored.RedoGame(after));
                TestAssert.Reject(() => restored.UndoGame(before));
                var xml = XDocument.Parse(Encoding.UTF8.GetString(encoded));
                xml.Root!.Element("Redo")!.SetAttributeValue("sha256", new string('0', 64));
                TestAssert.Reject(() => HistoryXml.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml.ToString()))));
                xml = XDocument.Parse(Encoding.UTF8.GetString(encoded));
                xml.Root!.SetAttributeValue("schemaVersion", "99");
                TestAssert.Reject(() => HistoryXml.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml.ToString()))));
                xml = XDocument.Parse(Encoding.UTF8.GetString(encoded));
                xml.Root!.Element("Redo")!.SetAttributeValue("bytes", "2147483647");
                TestAssert.Reject(() => HistoryXml.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml.ToString()))));
                TestAssert.Reject(() => HistoryXml.Read(new MemoryStream(encoded.Take(encoded.Length / 2).ToArray())));
            }

            foreach (var pair in new[]
            {
                new[] { Array.Empty<byte>(), before },
                new[] { before, Array.Empty<byte>() },
                new[] { Array.Empty<byte>(), Array.Empty<byte>() },
                new[] { before, before }
            })
            {
                var change = Fixtures.Change("diff-empty", null, pair[0], pair[1]);
                using var input = new MemoryStream(HistoryXml.Write(change));
                var read = HistoryXml.Read(input);
                TestAssert.Bytes(pair[0], read.UndoGame(pair[1]));
                TestAssert.Bytes(pair[1], read.RedoGame(pair[0]));
            }

            var dtd = "<!DOCTYPE HistoryChange [<!ENTITY x SYSTEM 'file:///C:/Windows/win.ini'>]><HistoryChange schemaVersion='1'><Metadata>&x;</Metadata></HistoryChange>";
            TestAssert.Reject(() => HistoryXml.Read(new MemoryStream(Fixtures.Text(dtd))));
            TestAssert.Reject(() => new ImageIdentityDto(-1, new string('0', 64)));
            TestAssert.Reject(() => new HistorySession(null!));
            TestAssert.Reject(() => Fixtures.Change("../escape", null, before, after));
            TestAssert.Reject(() => new HistoryChangeDto(Fixtures.Change("diff-x", null, before, after).Metadata,
                new byte[] { 255 }, new HistoryPayloadDto("literal", before), new HistoryPayloadDto("literal", after)));
        }
    }
}
