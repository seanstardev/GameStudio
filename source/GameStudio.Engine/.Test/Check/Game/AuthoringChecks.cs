using System;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class AuthoringChecks
    {
        internal static async Task RunAsync()
        {
            await DataPlanChecks.RunAsync();

            var storage = new MemoryProjectStorage();
            var original = ContainerCodec.Write(ContainerChecks.Fixture());

            storage.Seed("game.html", original);
            using var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;
            var saved = await session.WriteAuthoredAsync("scene-layout", "{\"positions\":[1,2,3]}", null);

            Program.Check(saved.Saved && saved.Record?.Kind == "data", "Editor save returns authored record");
            Program.Check(saved.Record!.Revision.StartsWith("uid_authored_", StringComparison.Ordinal), "Authored revision combines embedded UID and text hash");
            var first = storage.Text("game.html");
            var history = await session.ReadHistoryAsync();

            Program.Check(history.Single().Kind == "data" && history.Single().Summary == "Save data document: scene-layout", "Authored history preserves kind and readable summary");
            var noChange = await session.WriteAuthoredAsync("scene-layout", "{ \"positions\": [1, 2, 3] }", saved.Record.Revision);

            Program.Check(noChange.Saved == false && noChange.Mutation.Outcome == MutationOutcomeEnum.Unchanged, "Same JSON payload is a genuine no-op");
            Program.Check((await session.ReadHistoryAsync()).Count == 1 && storage.Text("game.html") == first, "No-op creates no journal or replacement");
            await ConflictAsync(() => session.WriteAuthoredAsync("scene-layout", "{}", null), saved.Record.Revision);
            var missing = await session.WriteAuthoredAsync("missing", null, null, delete: true);

            Program.Check(missing.Deleted && missing.Saved == false, "Deleting missing authored record is a no-op");
            var removed = await session.WriteAuthoredAsync("scene-layout", null, saved.Record.Revision, delete: true);

            Program.Check(removed.Saved && removed.Deleted && removed.Record == null, "Authored deletion returns missing record");
            history = await session.ReadHistoryAsync();
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { history[0].Name });

            Program.Check(storage.Text("game.html") == first, "Undo deletion restores exact authored bytes");
            var restored = (await session.ReadAuthoredAsync()).Single();

            Program.Check(restored.Revision == saved.Record.Revision, "Undo restores exact authored revision");
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { history[1].Name });

            Program.Check(storage.Text("game.html") == original, "Undo first authored save restores original container");
            Program.Expect<ArgumentException>(() => AuthoredDocumentStore.Read(ContainerChecks.Fixture(), "../escape"));
            Program.Expect<ArgumentException>(() => AuthoredDocumentStore.Read(ContainerChecks.Fixture(), "con"));
            Program.Expect<ArgumentException>(() => AuthoredDocumentStore.Read(ContainerChecks.Fixture(), "key\n"));
            await InvalidPayloadAsync(session, "{\"bad\":1e999}");

            await InvalidPayloadAsync(session, new string('[', 66) + "0" + new string(']', 66));
            Program.Check((await session.ReadHistoryAsync()).Count == 2, "Invalid payload creates no history");
            var numeric = await session.WriteAuthoredAsync("numeric", "{\"n\":1.0,\"z\":-0}", null);
            var numericNoOp = await session.WriteAuthoredAsync("numeric", "{\"n\":1,\"z\":0}", numeric.Record!.Revision);

            Program.Check(numericNoOp.Saved == false, "Equivalent JSON numbers do not manufacture editor saves");
            var ordered = await session.WriteAuthoredAsync("ordered", "{\"9\":9,\"2\":2,\"01\":1}", null);
            var orderedNoOp = await session.WriteAuthoredAsync("ordered", "{\"2\":2,\"9\":9,\"01\":1}", ordered.Record!.Revision);

            Program.Check(orderedNoOp.Saved == false, "JavaScript array-index property order is preserved in payload comparison");
        }

        private static async Task ConflictAsync(Func<Task> action, string revision)
        {
            try
            {
                await action();
            }
            catch (RecordConflictException error)
            {
                Program.Check(error.CurrentRevision == revision, "Authored conflict reports current revision");

                return;
            }

            throw new InvalidOperationException(
                "Expected authored revision conflict.");
        }

        private static async Task InvalidPayloadAsync(ProjectSession session, string json)
        {
            try
            {
                await session.WriteAuthoredAsync("invalid", json, null);
            }
            catch (System.Text.Json.JsonException)
            {
                Program.Check(true, "Invalid finite/depth payload rejected before journal");

                return;
            }

            throw new InvalidOperationException(
                "Expected invalid payload.");
        }
    }
}
