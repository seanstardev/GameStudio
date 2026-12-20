using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace GameStudio.History.Test
{
    internal static class MetadataAuditChecks
    {
        internal static void Run(string projectsDirectory, string evidenceDirectory)
        {
            var source = Path.GetFullPath(projectsDirectory);
            var evidence = Path.GetFullPath(evidenceDirectory);
            if (evidence == source || evidence.StartsWith(Path.TrimEndingDirectorySeparator(source) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(
                    "Audit evidence must be outside the live project tree.", nameof(evidenceDirectory));

            var output = Path.Combine(evidence, "audit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(output);

            var report = new XElement("HistoryMetadataAudit", new XAttribute("sourceWrites", "none"),
                new XAttribute("snapshot", "read-only, non-atomic while app may be running"),
                new XAttribute("probeCheckpointId", "compatibility-probe; isolated copies only"));

            foreach (var folder in Directory.EnumerateDirectories(source).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                RejectLink(folder);
                if (File.Exists(Path.Combine(folder, "game.html")) == false)
                    continue;

                var name = Path.GetFileName(folder);
                var destination = Path.Combine(output, name);
                Directory.CreateDirectory(destination);
                var records = new Dictionary<string, HistoryMetadataDto>(StringComparer.Ordinal);
                var directory = Path.Combine(folder, "state/applied");

                if (Directory.Exists(directory))
                {
                    RejectLink(directory);
                    foreach (var file in Directory.EnumerateFiles(directory, "diff-*.xml").OrderBy(path => path, StringComparer.Ordinal))
                    {
                        var bytes = ReadShared(file);
                        var change = HistoryXml.Read(new MemoryStream(bytes, false));
                        records.Add(change.Metadata.Id, change.Metadata);

                        var metadata = change.Metadata.WithCheckpointId(change.Metadata.CheckpointId
                            ?? "compatibility-probe");

                        var enriched = new HistoryChangeDto(metadata, change.CopyOriginalPatch(), change.Undo, change.Redo, change.CopyLegacyExtras());
                        var written = HistoryXml.Write(enriched);
                        var read = HistoryXml.Read(new MemoryStream(written, false));
                        var expectedXml = XDocument.Load(new MemoryStream(HistoryXml.Write(change), false));
                        var actualXml = XDocument.Load(new MemoryStream(written, false));
                        actualXml.Root!.Element("Metadata")!.Attribute("checkpointId")!.Remove();
                        expectedXml.Root!.Element("Metadata")!.Attribute("checkpointId")?.Remove();
                        TestAssert.True(XNode.DeepEquals(expectedXml, actualXml),
                            "Only checkpoint identity may differ in enriched audit copies.");
                        TestAssert.Bytes(change.CopyOriginalPatch(), read.CopyOriginalPatch());
                        TestAssert.Bytes(change.CopyLegacyExtras(), read.CopyLegacyExtras());
                        TestAssert.Bytes(change.Undo.CopyBytes(), read.Undo.CopyBytes());
                        TestAssert.Bytes(change.Redo.CopyBytes(), read.Redo.CopyBytes());
                        TestAssert.True(change.Metadata.Before.Sha256 == read.Metadata.Before.Sha256
                            && change.Metadata.After.Sha256 == read.Metadata.After.Sha256
                            && change.Metadata.ParentId == read.Metadata.ParentId && change.Metadata.Id == read.Metadata.Id
                            && change.Metadata.State == read.Metadata.State, "Enrichment changed authoritative history metadata.");

                        var originalDirectory = Path.Combine(destination, "original");
                        var enrichedDirectory = Path.Combine(destination, "enriched-probe");
                        Directory.CreateDirectory(originalDirectory);
                        Directory.CreateDirectory(enrichedDirectory);
                        File.WriteAllBytes(Path.Combine(originalDirectory, Path.GetFileName(file)), bytes);
                        File.WriteAllBytes(Path.Combine(enrichedDirectory, Path.GetFileName(file)), written);
                    }
                }

                var statePath = Path.Combine(folder, "history-state.xml");
                XElement? state = null;
                if (File.Exists(statePath))
                {
                    var bytes = ReadShared(statePath);
                    File.WriteAllBytes(Path.Combine(destination, "observed-history-state.xml"), bytes);

                    using var reader = XmlReader.Create(new MemoryStream(bytes, false), new XmlReaderSettings
                    {
                        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024
                    });

                    state = XDocument.Load(reader).Root;
                }

                var selected = new HashSet<string>(StringComparer.Ordinal);
                var current = (string?)state?.Attribute("tipId");
                while (current != null)
                {
                    if (selected.Add(current) == false || records.TryGetValue(current, out var record) == false)
                        throw new InvalidDataException(
                            "Observed history chain is incomplete/cyclic; retry with Studio closed.");

                    current = record.ParentId;
                }

                var project = new XElement("Project", new XAttribute("name", name),
                    new XAttribute("records", records.Count), new XAttribute("selectedChain", selected.Count),
                    new XAttribute("retainedOutsideChain", records.Count - selected.Count),
                    new XAttribute("appliedMetadata", records.Values.Count(record => record.State == "applied")),
                    new XAttribute("undoneMetadata", records.Values.Count(record => record.State == "undone")),
                    new XAttribute("checkpointIdPresent", records.Values.Count(record => record.CheckpointId != null)),
                    new XAttribute("hasClearBoundary", state?.Attribute("boundaryId") != null),
                    new XAttribute("missingParentRecords", records.Values.Count(record => record.ParentId != null && records.ContainsKey(record.ParentId) == false)),
                    records.Values.OrderBy(record => record.Id, StringComparer.Ordinal).Select(record => new XElement("Record",
                        new XAttribute("id", record.Id), new XAttribute("state", record.State),
                        new XAttribute("roleFromCurrentState", selected.Contains(record.Id)
                            ? "selected-chain"
                            : "retained-outside-chain"),
                        new XAttribute("parentId", record.ParentId
                            ?? ""))));

                report.Add(project);
                Console.WriteLine("AUDIT " + name + ": " + records.Count + " records; " + selected.Count
                    + " on selected chain; " + (records.Count - selected.Count) + " retained outside it; no source files written.");
            }

            new XDocument(report).Save(Path.Combine(output, "audit.xml"));
            Console.WriteLine("PASS " + TestAssert.Count + " isolated payload-preservation checks. " + output);
        }

        private static byte[] ReadShared(string path)
        {
            RejectLink(path);
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (input.Length > 256 * 1024 * 1024)
                throw new InvalidDataException(
                    "Audit source exceeds its bounded read limit.");

            using var output = new MemoryStream();
            input.CopyTo(output);

            return output.ToArray();
        }

        private static void RejectLink(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException(
                    "Audit does not follow symbolic links or junctions.");
        }
    }
}
