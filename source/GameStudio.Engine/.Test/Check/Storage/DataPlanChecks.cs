using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal sealed class DataPlanChecks : IDataSavePlanner, IGameDocumentBridge
    {
        private readonly string _field;

        private DataPlanChecks(string field)
        {
            _field = field
                ?? throw new ArgumentNullException(nameof(field));
        }

        internal static async Task RunAsync()
        {
            var storage = new MemoryProjectStorage();
            storage.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));
            using var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;
            var added = await session.WriteAuthoredAsync("layout", "41", null);
            var revision = added.Record!.Revision;
            var before = storage.Text("game.html");
            var writes = storage.Writes.Count;
            session.DataPlanner = null;
            await WorkspaceFixture.ExpectAsync<IOException>(() => session.WriteAuthoredAsync("layout", "42", revision));

            await WorkspaceFixture.ExpectAsync<IOException>(() => session.WriteAuthoredAsync("layout", null, revision, true));

            foreach (var field in new[] { "path", "baseRevision", "revision", "action", "payload" })
            {
                session.DataPlanner = new DataPlanChecks(field);
                await WorkspaceFixture.ExpectAsync<InvalidDataException>(() => session.WriteAuthoredAsync("layout", "42", revision));
            }

            session.DataPlanner = new DataPlanChecks("broken");
            await WorkspaceFixture.ExpectAsync<JsonException>(() => session.WriteAuthoredAsync("layout", "42", revision));
            session.DataPlanner = new DataPlanChecks("lost");
            await WorkspaceFixture.ExpectAsync<IOException>(() => session.WriteAuthoredAsync("layout", null, revision, true));

            Program.Check(storage.Writes.Count == writes && storage.Text("game.html") == before
                && (await session.ReadHistoryAsync()).Count == 1, "Rejected Data plans leave game and History intact");

            session.DataPlanner = TestUserPlanner.Instance;
            var bridge = ContainerCodec.Bridge;

            try
            {
                foreach (var failure in new[] { "lost", "stale", "damaged" })
                {
                    ContainerCodec.Bridge = new DataPlanChecks(failure);

                    await WorkspaceFixture.ExpectAsync<IOException>(() => session.WriteAuthoredAsync("layout", "42", revision));
                    Program.Check(storage.Writes.Count == writes && storage.Text("game.html") == before
                        && (await session.ReadHistoryAsync()).Count == 1, "Rejected JavaScript publication preserves game and History: " + failure);
                }
            }
            finally
            {
                ContainerCodec.Bridge = bridge;
            }

            var retry = await session.WriteAuthoredAsync("layout", "42", revision);

            Program.Check(retry.Saved && retry.Record?.PayloadJson == "42", "Data retry reacquires the mutation lease");
        }

        public string ProcessDocument(string kind, string input, CancellationToken cancellation)
        {
            var reply = TestUserPlanner.Instance.ProcessDocument(kind, input, cancellation);
            if (kind != "write" || reply == "miss")
                return reply;
            if (_field == "lost")
                throw new IOException(
                    "Simulated renderer loss after encoding.");

            return _field == "stale"
                ? "!" + reply.Substring(1)
                : reply + "!";
        }

        public async Task<string> PlanDataAsync(DataSaveRequestDto request, CancellationToken cancellation)
        {
            var json = await TestUserPlanner.Instance.PlanDataAsync(request, cancellation);
            if (_field == "lost")
                throw new IOException(
                    "Simulated lost reply.");
            if (_field == "broken")
                return "{";

            var plan = JsonNode.Parse(json)!.AsObject();

            if (_field == "payload")
            {
                // Even a matching hash must not authorize a different document.
                plan["text"] = "999";
                plan["revision"] = request.CurrentUid + ":" + ContentIdentity.Hash(Encoding.UTF8.GetBytes("999"));
            }
            else
            {
                plan[_field] = "unexpected";
            }

            return plan.ToJsonString();
        }
    }
}
