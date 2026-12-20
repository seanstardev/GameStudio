using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class UserPlanChecks
    {
        internal static async Task RunAsync()
        {
            var storage = new MemoryProjectStorage();
            storage.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));
            var store = TestUserPlanner.Create(storage);
            var first = await store.WriteAsync("user", "slot", "41", null);
            var revision = first.Record!.Revision;
            var writes = storage.Writes.Count;

            store.UserPlanner = null;
            await WorkspaceFixture.ExpectAsync<IOException>(() => store.WriteAsync("user", "slot", "42", revision));

            await WorkspaceFixture.ExpectAsync<IOException>(() => store.WriteAsync("user", "slot", null, revision, true));

            foreach (var field in new[] { "path", "revision", "baseRevision", "action", "payload", "duplicate", "broken" })
            {
                store.UserPlanner = new DamagedPlanner(field);
                await WorkspaceFixture.ExpectAsync<InvalidDataException>(() => store.WriteAsync("user", "slot", "42", revision));
            }

            var current = await store.ReadAsync("user", "slot");

            Program.Check(storage.Writes.Count == writes && current?.Revision == revision && current.PayloadJson == "41",
                "Missing planner and damaged plans cannot mutate User data or backups");

            store.UserPlanner = TestUserPlanner.Instance;
            var saved = await store.WriteAsync("user", "slot", "42", revision);

            Program.Check(saved.Record?.PayloadJson == "42", "A rejected plan releases the mutation lease");
        }

        private sealed class DamagedPlanner : IUserSavePlanner
        {
            private readonly string _field;

            internal DamagedPlanner(string field)
            {
                _field = field
                    ?? throw new ArgumentNullException(nameof(field));
            }

            public async Task<string> PlanUserAsync(UserSaveRequestDto request, CancellationToken cancellation)
            {
                var json = await TestUserPlanner.Instance.PlanUserAsync(request, cancellation);
                if (_field == "broken")
                    return "{";
                if (_field == "duplicate")
                    return "{\"action\":\"delete\"," + json.Substring(1);

                var plan = JsonNode.Parse(json)!.AsObject();

                if (_field == "payload")
                {
                    var envelope = JsonNode.Parse(plan["text"]!.GetValue<string>())!.AsObject();
                    envelope["payload"] = 999;
                    plan["text"] = envelope.ToJsonString();
                }
                else
                {
                    plan[_field] = "unexpected";
                }

                return plan.ToJsonString();
            }
        }
    }
}
