using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class HistoryOrderChecks
    {
        internal static async Task RunAsync()
        {
            await ChainOrderIgnoresDisplayDatesAsync();

        }

        private static async Task ChainOrderIgnoresDisplayDatesAsync()
        {
            var storage = new MemoryProjectStorage();
            storage.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));
            var baseline = storage.Text("game.html");
            using var session = await ProjectSession.OpenAsync(storage);
            await session.ApplyAsync("diff-z", "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n");

            await session.ApplyAsync("diff-a", "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n");
            var final = storage.Text("game.html");

            foreach (var name in new[] { "diff-z", "diff-a" })
            {
                var path = "state/applied/" + name + ".xml";
                var xml = XElement.Parse(storage.Text(path)!);
                xml.Element("Metadata")!.SetAttributeValue("capturedAt", "2026-01-01T00:00:00.0000000+00:00");
                storage.Seed(path, xml.ToString());
            }

            var rows = await session.ReadHistoryAsync();
            Program.Check(rows.Select(row => row.DiffId).SequenceEqual(new[] { "diff-a", "diff-z" }),
                "Verified chain order survives equal timestamps and inverse lexical filenames");
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, HistoryQuery.Range(rows, HistoryDirectionEnum.Undo, "diff-z.xml"));
            Program.Check(storage.Text("game.html") == baseline, "Equal-time chain undoes exactly");

            foreach (var name in new[] { "diff-z", "diff-a" })
            {
                var path = "state/redo/" + name + ".xml";
                var xml = XElement.Parse(storage.Text(path)!);
                xml.Element("Metadata")!.SetAttributeValue("undoneAt", "2026-01-01T00:00:00.0000000+00:00");
                storage.Seed(path, xml.ToString());
            }

            rows = await session.ReadHistoryAsync();
            var redo = HistoryQuery.Range(rows, HistoryDirectionEnum.Redo, "diff-a.xml");
            Program.Check(redo.SequenceEqual(new[] { "diff-z.xml", "diff-a.xml" }), "Redo follows the graph instead of presentation dates");
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, redo);
            Program.Check(storage.Text("game.html") == final, "Equal-time redo restores exact final bytes");
        }
    }
}
