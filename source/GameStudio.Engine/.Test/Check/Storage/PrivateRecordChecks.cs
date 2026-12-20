using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class PrivateRecordChecks
    {
        internal static async Task RunAsync()
        {
            var storage = new MemoryProjectStorage();
            var html = ContainerCodec.Write(ContainerChecks.Fixture());

            storage.Seed("game.html", html);
            var records = TestUserPlanner.Create(storage);

            Program.Check(await records.ReadAsync("user", "slot-1") == null, "Missing private record is explicit");
            var first = await records.WriteAsync("user", "slot-1", "{\"score\":10}", null);
            var firstBytes = storage.Text("user/slot-1.json");
            var second = await records.WriteAsync("user", "slot-1", "{\"score\":20}", first.Record!.Revision);

            Program.Check(first.Record.Revision != second.Record!.Revision, "Every private save receives a new revision");
            Program.Check(storage.Text("user/slot-1.json.bak") == firstBytes, "Private save preserves exact last-good bytes");
            Program.Check((await records.ListAsync("user")).Single().PayloadJson == "{\"score\":20}", "Backup is excluded from game record list");

            try
            {
                await records.WriteAsync("user", "slot-1", "{}", first.Record.Revision);
                throw new InvalidOperationException(
                    "Expected private revision conflict.");
            }
            catch (RecordConflictException error)
            {
                Program.Check(error.CurrentRevision == second.Record.Revision, "Private conflict carries current revision");
            }

            for (var index = 0; index < 18; index++)
            {
                var saved = await records.WriteAsync("user", "setting-" + index, "null", null);

                await records.WriteAsync("user", "setting-" + index, "true", saved.Record!.Revision);
            }

            var backups = (await storage.ListAsync("user")).Where(name => name.EndsWith(".bak", StringComparison.Ordinal)).ToArray();

            Program.Check(backups.Length == 16 && backups.Contains("setting-0.json.bak") == false && backups.Contains("setting-17.json.bak"), "Private backups retain newest sixteen by actual write time");
            var count = storage.Writes.Count;

            await records.WriteAsync("user", "missing", null, null, delete: true);

            Program.Check(storage.Writes.Count == count, "Deleting absent private record causes no filesystem mutation");
            await records.WriteAsync("user", "slot-1", null, second.Record.Revision, delete: true);

            Program.Check(await records.ReadAsync("user", "slot-1") == null, "Private delete removes active envelope");
            Program.Check(storage.Text("user/slot-1.json.bak")!.Contains("20"), "Private delete retains last-good operational backup");
            Program.Check(storage.Text("game.html") == html && (await storage.ListAsync("state/applied")).Count == 0, "Private autosave leaves source and history untouched");
            Program.Expect<ArgumentException>(() => records.ReadAsync("data", "scene-layout"));
            Program.Expect<ArgumentException>(() => records.WriteAsync("user", "nul", "{}", null));
            storage.Seed("user/broken.json", "{\"format\":\"wrong\"}");

            try
            {
                await records.WriteAsync("user", "broken", "{}", null);
                throw new InvalidOperationException(
                    "Expected corrupt record rejection.");
            }
            catch (InvalidDataException)
            {
                Program.Check(storage.Text("user/broken.json") == "{\"format\":\"wrong\"}", "Corrupt private envelope is preserved for diagnosis");
            }

            await UncertainRecordAsync();

            await UserPlanChecks.RunAsync();
        }

        private static async Task UncertainRecordAsync()
        {
            var storage = new MemoryProjectStorage();

            storage.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));

            storage.AfterWrite = path =>
            {
                if (path == "user/slot-1.json")
                    throw new IOException(
                        "Injected failure after private record replacement.");
            };

            var records = TestUserPlanner.Create(storage);

            try
            {
                await records.WriteAsync("user", "slot-1", "{\"level\":7}", null);
                throw new InvalidOperationException(
                    "Expected uncertain private write.");
            }
            catch (RecordMutationException error)
            {
                Program.Check(error.Outcome == MutationOutcomeEnum.RecoveryRequired && error.Kind == "user" && error.Key == "slot-1", "Uncertain private write retains typed outcome and record identity");
            }

            storage.AfterWrite = null;
            Program.Check((await records.ReadAsync("user", "slot-1"))!.PayloadJson == "{\"level\":7}", "Failed acknowledgement never falsely claims private record rollback");
        }
    }
}
