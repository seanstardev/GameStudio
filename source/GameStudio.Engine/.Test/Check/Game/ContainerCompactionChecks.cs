using System;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ContainerCompactionChecks
    {
        internal static async Task RunAsync()
        {
            const string data = "{\r\n\t\"x\": 10,\r\n\t\"label\": \"雪 <script> quoted\\\" text\"\r\n}\r\n";
            var catalog = ContainerChecks.Fixture().CopyCatalog();

            catalog["entries"]!.AsArray().Add(new JsonObject
            {
                ["uid"] = "uid_compact_data",
                ["path"] = "data/layout.json",
                ["mediaType"] = "application/json",
                ["lines"] = ContainerCodec.Lines(data)
            });

            var compact = ContainerCodec.WriteCatalog(catalog);
            var start = compact.IndexOf("id=\"gamestudio-bundle\">", StringComparison.Ordinal) + "id=\"gamestudio-bundle\">".Length;
            var end = compact.IndexOf("\n</script>", start, StringComparison.Ordinal);
            var container = ContainerCodec.Read(compact);
            var formattedCatalog = EngineJson.Object(container.CatalogJson).ToJsonString(EngineJson.Indented).Replace("<", "\\u003c");
            var formatted = compact.Substring(0, start) + formattedCatalog + compact.Substring(end);

            Program.Check(compact.Length < formatted.Length, "Container output removes structural JSON indentation");
            Program.Check(compact.Substring(start, end - start).Contains("\n\"entries\":[\n", StringComparison.Ordinal),
                "Full writer puts catalogue entries on separate lines");
            Program.Check(compact.Substring(start, end - start).Contains('<') == false,
                "Compact catalogue retains safe less-than escaping");
            Program.Check(container.Resources.Single(item => item.Path == "data/layout.json").Text == data,
                "Writing compact container JSON preserves Data tabs, CRLF, Unicode, quotes and final newline exactly");
            Program.Check(ContainerCodec.Read(formatted).Resources.Single(item => item.Path == "data/layout.json").Text == data,
                "Reading an existing formatted container preserves the same source bytes");

            var originalExport = await SourceExport.PrepareAsync(Encoding.UTF8.GetBytes(formatted), "Reference fixture");
            var compactExport = await SourceExport.PrepareAsync(Encoding.UTF8.GetBytes(compact), "Reference fixture");
            Program.Check(originalExport.SourceHash != compactExport.SourceHash && originalExport.Corpus == compactExport.Corpus
                && originalExport.Inventory == compactExport.Inventory && originalExport.ReferenceSection == compactExport.ReferenceSection,
                "Container encoding changes only private source identity, leaving complete agent input unchanged");
            Program.Check(originalExport.Documents.All(document =>
                originalExport.Attachment(document.Uid).CopyBytes().SequenceEqual(compactExport.Attachment(document.Uid).CopyBytes())),
                "Every individual agent attachment is byte-identical");

            Program.Check(originalExport.ReferenceHash == compactExport.ReferenceHash
                && originalExport.Inventory == compactExport.Inventory,
                "Inventory paths and reference identity remain unchanged");

            var storage = new MemoryProjectStorage();
            storage.Seed("game.html", formatted);
            var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;

            try
            {
                var oldRecord = (await session.ReadAuthoredAsync()).Single();
                var noop = await session.WriteAuthoredAsync("layout", oldRecord.PayloadJson, oldRecord.Revision);
                Program.Check(noop.Saved == false && storage.Text("game.html") == formatted,
                    "A no-op save does not silently rewrite an existing formatted game");

                await session.WriteAuthoredAsync("layout", "{\"x\":11,\"label\":\"雪 <script>\"}", oldRecord.Revision);
                var first = storage.Text("game.html")!;
                var firstRecord = (await session.ReadAuthoredAsync()).Single();
                var firstData = ContainerCodec.Read(first).Resources.Single(item => item.Path == "data/layout.json").Text;
                Program.Check(firstData == DataJsonFormatter.Format(firstRecord.PayloadJson),
                    "Changed Data uses compact multiline serialization");
                Program.Check(first == ContainerCodec.WriteUncached(ContainerCodec.ReadUncached(first)),
                    "First changed save produces the exact compact full-writer result");

                await session.WriteAuthoredAsync("layout", "{\"x\":12,\"label\":\"雪 <script>\"}", firstRecord.Revision);
                var second = storage.Text("game.html")!;
                Program.Check(second == ContainerCodec.WriteUncached(ContainerCodec.ReadUncached(second)),
                    "Subsequent incremental saves remain identical to full compact serialization");
                var rows = await session.ReadHistoryAsync();
                Program.Check(rows.Count == 2, "Only the two changed Data saves create History entries");

                await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows[0].Name });
                Program.Check(storage.Text("game.html") == first, "Undo restores the exact preceding compact image");
                await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows[1].Name });
                Program.Check(storage.Text("game.html") == formatted, "Undo crosses back to the exact larger formatted image");

                await session.CloseAsync();
                session = await ProjectSession.OpenAsync(storage);
                await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { rows[1].Name });
                Program.Check(storage.Text("game.html") == first, "Redo after reopen restores the exact first compact image");
                await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { rows[0].Name });
                Program.Check(storage.Text("game.html") == second, "Redo restores the exact incremental compact image");
            }
            finally
            {
                await session.CloseAsync();
            }
        }
    }
}
