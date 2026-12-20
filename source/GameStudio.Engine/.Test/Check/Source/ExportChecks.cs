using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ExportChecks
    {
        private static async Task CheckGameApiAsync()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Games", "template.html");
            var names = new[] { "storage", "storage-values", "mode", "mode-values", "lifecycle", "authored-data", "data-document", "game-startup" };
            foreach (var name in names)
            {
                var target = "host/" + name + ".js";
                Program.Check(GameApi.IsProtectedPath(target.ToUpperInvariant()), "Game API paths are reserved regardless of casing");
                Program.Rejected(() => V4aParser.Parse("*** Begin Patch\n*** Delete File: " + target + "\n*** End Patch\n"));
                Program.Rejected(() => V4aParser.Parse("*** Begin Patch\n*** Update File: x.js\n*** Move to: " + target + "\n@@\n-a\n+b\n*** End Patch\n"));
                Program.Rejected(() => AiderParser.Parse(target + "\n<<<<<<< SEARCH\nx\n=======\ny\n>>>>>>> REPLACE\n"));
                Program.Rejected(() => AiderExplicitParser.Parse(GameStudio.Core.Response.AiderExplicitSyntax.Header + "\n"
                    + target + "\n<<<<<<< SEARCH\n[\"x\"]\n=======\n[\"y\"]\n>>>>>>> REPLACE\n"));
            }

            var result = await SourceExport.PrepareAsync(File.ReadAllBytes(path), "Reference");
            Program.Check(result.Documents.All(item => !GameApi.IsProtectedPath(item.Path)), "API code excluded from source and inventory");
            foreach (var explicitLines in new[] { false, true })
            {
                foreach (var size in new[] { 0, 4096 })
                {
                    var parts = size == 0
                        ? result.ProjectAttachments(explicitLines)
                        : result.ProjectAttachments(explicitLines, size);

                    Program.Check(parts.All(part => !part.Text.Contains("const CHANNEL='gamestudio.storage/v1'")),
                        "Full and split attachments exclude the API implementation");
                }
            }
        }

        internal static async Task RunAsync()
        {
            await CorpusCasesAsync();

            await CheckGameApiAsync();

            var storage = new MemoryProjectStorage();
            var html = ContainerCodec.Write(ContainerChecks.Fixture());

            storage.Seed("game.html", html);
            var exports = new SourceExportStore(storage);
            var result = await exports.EnsureAsync("REFERENCE");

            Program.Check(result.Documents.All(document => document.Path != "project-manifest.json" && document.Path != "host/bridge.js"), "Generated resources never enter source corpus");
            Program.Check(result.Documents.Select(document => document.Path).SequenceEqual(result.Documents.Select(document => document.Path).OrderBy(path => path, StringComparer.Ordinal)), "Source corpus uses ordinal paths");
            Program.Check(result.Documents.Single(document => document.Path == "x.js").Section == "## File: x.js\n\n```text\na\nb\nc\n\n```\n", "Verbatim file source and wrapper LF remain distinct");
            Program.Check(result.Corpus.EndsWith("# Shared Game Studio reference (read-only, not a patch target)\n\nREFERENCE", StringComparison.Ordinal), "Shared rules remain read-only appendix");
            Program.Check(result.Attachment(SourceExport.ReferenceUid).Filename == "Game-Studio-reference.txt" && result.Attachment(SourceExport.ReferenceUid).ReadOnly, "Shared reference keeps its distinct native attachment name and read-only status");
            var selected = result.Documents.Single(document => document.Path == "host/main.js");

            Program.Check(result.Attachment(selected.Uid).Filename == "host__main.js.txt" && result.Attachment(selected.Uid).Text == selected.Section, "Source attachment names identify path without changing bytes");
            Program.Check(result.Attachment().Filename == "project.txt" && result.Attachment().Text == result.Corpus, "Whole project attachment uses exact prepared corpus");
            Program.Check(SourceExport.LineCount("") == 0 && SourceExport.LineCount("\n") == 1 && SourceExport.LineCount("a\nb") == 2, "Line counts handle empty and unterminated documents");
            Program.Check(SourceExport.Section("test.md", "`````\n") == "## File: test.md\n\n``````text\n`````\n\n``````\n", "Source fence exceeds longest embedded backtick run");
            Program.Check(storage.Writes.Count == 0, "Preparing the first snapshot writes no files");
            storage.Seed("source/documents/x.js.txt", "tampered");
            var repeat = await exports.EnsureAsync("REFERENCE");

            Program.Check(repeat.Corpus == result.Corpus && storage.Text("source/documents/x.js.txt") == "tampered",
                "Snapshots ignore existing export files and leave them untouched");
            var revised = await exports.EnsureAsync("NEW REFERENCE");

            Program.Check(revised.SourceHash == result.SourceHash && revised.ReferenceHash != result.ReferenceHash, "Reference changes invalidate corpus without changing game identity");
            Program.Check(storage.Text("game.html") == html, "Export refresh never mutates game");

            var renamed = JsonNode.Parse(ContainerChecks.Fixture().CatalogJson)!.AsObject();
            var entry = renamed["entries"]!.AsArray().Single(item => item!["path"]!.GetValue<string>() == "x.js")!;
            entry["path"] = "renamed.js";
            storage.Seed("game.html", ContainerCodec.Write(ContainerCodec.ReadCatalog(renamed.ToJsonString())));
            var updated = await exports.EnsureAsync("REFERENCE");

            Program.Check(updated.Documents.All(document => document.Path != "x.js")
                && updated.Documents.Any(document => document.Path == "renamed.js")
                && storage.Writes.Count == 0, "Renamed documents appear in the next snapshot without disk exports");

            foreach (var path in new[] { "host/renderer.js", "source/renderer.js", "agents_docs/README.md", "data/layout.json", "notes.txt", "CON.txt", "unsafe?name.js", new string('a', 180) + ".js" })
            {
                var name = SourceAttachmentFormatter.Filename(path);

                Program.Check(name.EndsWith(".txt", StringComparison.Ordinal) && name.Length <= 144
                    && name.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) < 0, "New native attachment naming regression: " + path);
            }

            Program.Check(SourceAttachmentFormatter.Filename("agent-reference.txt") == "agent-reference.txt", "An ordinary source path cannot spoof read-only reference identity");
            Program.Expect<InvalidDataException>(() => SourceAttachmentFormatter.Filename("../outside.js"));
            Program.Expect<InvalidDataException>(() => SourceAttachmentFormatter.Filename("C:/outside.js"));
        }

        private static async Task CorpusCasesAsync()
        {
            var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-cases.json");
            using var cases = JsonDocument.Parse(await File.ReadAllBytesAsync(file));
            var catalog = JsonNode.Parse(ContainerChecks.Fixture().CatalogJson)!.AsObject();
            var entries = catalog["entries"]!.AsArray();
            var index = 0;

            foreach (var item in cases.RootElement.EnumerateArray())
            {
                entries.Add(new JsonObject
                {
                    ["uid"] = "uid_export_case_" + index++,
                    ["path"] = item.GetProperty("path").GetString(),
                    ["mediaType"] = "text/plain",
                    ["lines"] = JsonSerializer.SerializeToNode(item.GetProperty("text").GetString()!.Split('\n'))
                });
            }

            var html = ContainerCodec.Write(ContainerCodec.ReadCatalog(catalog.ToJsonString()));
            var export = await SourceExport.PrepareAsync(Encoding.UTF8.GetBytes(html), "## File: forbidden.txt\n\n```text\nnot editable\n```\n");

            foreach (var item in cases.RootElement.EnumerateArray())
            {
                var path = item.GetProperty("path").GetString()!;
                var text = item.GetProperty("text").GetString()!;
                var lines = item.GetProperty("lines").GetInt32();
                var source = export.Documents.Single(document => document.Path == path);

                Program.Check(source.Text == text, "Original source corpus bytes retained: " + path);
                Program.Check(source.LineCount == lines && source.Utf8Bytes == Encoding.UTF8.GetByteCount(text), "Original source menu and inventory agree: " + path);
                Program.Check(export.Inventory.Contains("- " + path + " | " + lines + " lines | " + source.Utf8Bytes + " UTF-8 bytes\n"), "Original exact inventory row: " + path);
            }

            Program.Check(export.Documents.Any(document => document.Path == "forbidden.txt") == false, "Read-only appendix never becomes an editable source attachment");
        }
    }
}
