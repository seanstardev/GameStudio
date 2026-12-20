using System;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class HistoryScanChecks
    {
        internal static async Task RunAsync()
        {
            var storage = new MemoryProjectStorage();
            storage.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));
            using var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;
            await session.ApplyAsync("diff-scan-one", "*** Begin Patch\n*** Add File: one.md\n+one\n*** End Patch\n");

            await session.ApplyAsync("diff-scan-two", "*** Begin Patch\n*** Add File: two.md\n+two\n*** End Patch\n");
            var entries = await session.ReadHistoryAsync();
            storage.Reads.Clear();
            var prepared = await session.PrepareAuthoredAsync("layout", "{\"x\":1}", null);

            try
            {
                foreach (var entry in entries)
                    Program.Check(storage.Reads.Count(path => path == "state/applied/" + entry.Name) == 0,
                        "Authored preparation streams unchanged metadata without whole-record allocation: " + entry.Name);
                storage.Reads.Clear();
                await prepared.CommitAsync();

                foreach (var entry in entries)
                    Program.Check(storage.Reads.Count(path => path == "state/applied/" + entry.Name) == 0,
                        "Commit uses streaming metadata instead of complete prior patch reads: " + entry.Name);
            }
            finally
            {
                prepared.Dispose();
                await prepared.Completion;
            }
            var current = await session.ReadCurrentHistoryAsync();
            var journal = "state/applied/" + current.First().Name;
            var original = storage.Text(journal)!;
            storage.Seed(journal, "invalid external replacement");

            try
            {
                using var rejected = await session.PrepareAuthoredAsync("another", "{}", null);
                throw new InvalidOperationException(
                    "An external journal replacement was hidden by metadata reuse.");
            }
            catch (System.Xml.XmlException)
            {
                Program.Check(true, "A later mutation freshly rejects corruption of the current record");
            }
            finally
            {
                storage.Seed(journal, original);
            }
            var after = await session.ReadHistoryAsync();
            var bytes = storage.Text("game.html");
            var undo = HistoryQuery.Range(after, HistoryDirectionEnum.Undo, entries.Last().Name);
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, undo);

            var undone = await session.ReadHistoryAsync();
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo,
                HistoryQuery.Range(undone, HistoryDirectionEnum.Redo, after.First().Name));
            Program.Check(storage.Text("game.html") == bytes, "Metadata scan reuse preserves exact full-range Undo/Redo bytes");
        }
    }
}
