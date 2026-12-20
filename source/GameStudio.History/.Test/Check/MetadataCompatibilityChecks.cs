using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Xml.Linq;

namespace GameStudio.History.Test
{
    internal static class MetadataCompatibilityChecks
    {
        internal static void Run(string root, string? previousAssembly = null)
        {
            var before = Fixtures.Text("<html>before</html>");
            var after = Fixtures.Text("<html>after</html>");
            var original = Fixtures.Change("diff-compatibility", null, before, after);
            var legacy = HistoryXml.Write(original);

            TestAssert.True(original.Metadata.CheckpointId == null, "Legacy metadata must remain unassigned.");
            TestAssert.True(XDocument.Load(new MemoryStream(legacy)).Root!.Element("Metadata")!.Attribute("checkpointId") == null,
                "Normal production writes must not introduce an invented checkpoint ID.");
            TestAssert.Bytes(legacy, HistoryXml.Write(HistoryXml.Read(new MemoryStream(legacy))));

            var metadata = original.Metadata.WithCheckpointId("checkpoint-test-1");
            var enriched = new HistoryChangeDto(metadata, original.CopyOriginalPatch(), original.Undo, original.Redo, original.CopyLegacyExtras());
            var encoded = HistoryXml.Write(enriched);
            var restored = HistoryXml.Read(new MemoryStream(encoded));
            var header = HistoryXml.ReadMetadata(new MemoryStream(encoded));

            TestAssert.True(original.Metadata.CheckpointId == null && metadata.CheckpointId == "checkpoint-test-1",
                "Checkpoint enrichment must return immutable metadata without changing its source.");
            TestAssert.True(header.CheckpointId == metadata.CheckpointId && restored.Metadata.CheckpointId == metadata.CheckpointId,
                "Full and metadata-only readers must agree on optional checkpoint identity.");
            TestAssert.Bytes(original.CopyOriginalPatch(), restored.CopyOriginalPatch());
            TestAssert.Bytes(original.Undo.CopyBytes(), restored.Undo.CopyBytes());
            TestAssert.Bytes(original.Redo.CopyBytes(), restored.Redo.CopyBytes());
            TestAssert.Bytes(original.CopyLegacyExtras(), restored.CopyLegacyExtras());
            TestAssert.Bytes(before, restored.UndoGame(after));
            TestAssert.Bytes(after, restored.RedoGame(before));
            TestAssert.Reject(() => metadata.WithCheckpointId(null!));
            TestAssert.Reject(() => metadata.WithCheckpointId("../invalid"));

            var unknown = XDocument.Load(new MemoryStream(encoded));
            unknown.Root!.Element("Metadata")!.SetAttributeValue("unexpected", "value");
            TestAssert.Reject(() => HistoryXml.Read(new MemoryStream(Fixtures.Text(unknown.ToString()))));
            var invalid = XDocument.Load(new MemoryStream(encoded));
            invalid.Root!.Element("Metadata")!.SetAttributeValue("checkpointId", "");
            TestAssert.Reject(() => HistoryXml.ReadMetadata(new MemoryStream(Fixtures.Text(invalid.ToString()))));
            VerifyStatusRewrites(root, enriched, legacy, before, after);

            if (previousAssembly != null)
                VerifyPreviousReader(previousAssembly, legacy, encoded);
        }

        private static void VerifyStatusRewrites(string root, HistoryChangeDto change, byte[] legacy, byte[] before, byte[] after)
        {
            var folder = Path.Combine(root, "optional-checkpoint-id");
            var storage = HistoryFileStorage.Create(folder, before, "test-game");
            var session = new HistorySession(storage);
            session.Initialize("test-game");
            var now = DateTimeOffset.UtcNow;
            session.Commit(change, now);
            session.UndoThrough(change.Metadata.Id, now);
            var undone = session.ReadChange(change.Metadata.Id);

            TestAssert.True(undone.Metadata.CheckpointId == change.Metadata.CheckpointId && undone.Metadata.State == "undone",
                "Undo status rewrites must retain optional checkpoint identity.");
            TestAssert.Bytes(before, File.ReadAllBytes(Path.Combine(folder, "game.html")));
            session.RedoThrough(change.Metadata.Id, now);
            var redone = new HistorySession(new HistoryFileStorage(folder, "test-game")).ReadChange(change.Metadata.Id);

            TestAssert.True(redone.Metadata.CheckpointId == change.Metadata.CheckpointId && redone.Metadata.State == "applied",
                "Redo and reopened readers must retain optional checkpoint identity.");
            TestAssert.Bytes(after, File.ReadAllBytes(Path.Combine(folder, "game.html")));
            TestAssert.Bytes(change.CopyOriginalPatch(), redone.CopyOriginalPatch());
            TestAssert.Bytes(change.Undo.CopyBytes(), redone.Undo.CopyBytes());
            TestAssert.Bytes(change.Redo.CopyBytes(), redone.Redo.CopyBytes());
            TestAssert.True(HistoryXml.Read(new MemoryStream(legacy)).Metadata.CheckpointId == null,
                "Existing records remain valid without optional checkpoint identity.");
        }

        private static void VerifyPreviousReader(string path, byte[] legacy, byte[] enriched)
        {
            var context = new AssemblyLoadContext("previous-history-reader", true);

            try
            {
                var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(path));
                var reader = assembly.GetType("GameStudio.History.HistoryXml")!.GetMethod("Read")!;
                var oldMetadata = assembly.GetType("GameStudio.History.HistoryMetadataDto")!;
                var signatures = typeof(HistoryMetadataDto).GetConstructors().Select(Signature).ToArray();

                TestAssert.True(oldMetadata.GetConstructors().All(constructor => signatures.Contains(Signature(constructor))),
                    "Existing public constructor signatures must remain binary-compatible.");
                TestAssert.True(reader.Invoke(null, new object[] { new MemoryStream(legacy) }) != null,
                    "The frozen previously deployed reader must still accept unchanged records.");

                try
                {
                    reader.Invoke(null, new object[] { new MemoryStream(enriched) });
                    throw new Exception(
                        "Expected the old strict reader to reject the additive attribute.");
                }
                catch (TargetInvocationException error) when (error.InnerException is InvalidDataException)
                {
                    TestAssert.True(true, "Old-reader incompatibility must be explicit: deploy the compatible reader before enriching files.");
                }
            }
            finally
            {
                context.Unload();
            }
        }

        private static string Signature(ConstructorInfo constructor)
            => string.Join("|", constructor.GetParameters().Select(parameter => parameter.ParameterType.FullName));
    }
}
