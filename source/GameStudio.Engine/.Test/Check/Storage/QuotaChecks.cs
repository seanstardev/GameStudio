using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class QuotaChecks
    {
        internal static async Task RunAsync()
        {
            var memory = new MemoryProjectStorage();

            var html = ContainerCodec.Write(ContainerChecks.Fixture());

            memory.Seed("game.html", html);

            var records = TestUserPlanner.Create(memory);

            await records.ReadInitialAsync();

            memory.Reads.Clear();

            var saved = await records.WriteAsync("user", "slot-1", "true", null);

            Program.Check(!memory.Reads.Contains("game.html"), "Warm quota check streams the game without materialising it");

            var writesBeforeChange = memory.Writes.Count;

            memory.Seed("game.html", html.Replace("gamestudio-bundle", "gamestudio-bundlx"));

            await InvalidAsync(() => records.WriteAsync("user", "slot-1", "false", saved.Record!.Revision));

            Program.Check(memory.Writes.Count == writesBeforeChange, "Same-length replacement invalidates quota before backup or write");

            memory.Seed("game.html", html);

            await records.WriteAsync("user", "slot-1", "false", saved.Record!.Revision);

            var payload = "\"" + new string('x', 1024 * 1024) + "\"";
            var first = await records.WriteAsync("user", "large-0", payload, null);
            var envelope = JsonNode.Parse(first.Record!.EnvelopeJson)!.AsObject();

            for (var index = 1; index < 10; index++)
            {
                envelope["key"] = "large-" + index;
                memory.Seed("user/large-" + index + ".json", envelope.ToJsonString());
            }

            var batchMemory = new MemoryProjectStorage();
            var catalog = JsonNode.Parse(ContainerChecks.Fixture().CatalogJson)!.AsObject();

            for (var index = 0; index < 10; index++)
            {
                catalog["entries"]!.AsArray().Add(new JsonObject
                {
                    ["uid"] = "uid_quota_" + index, ["path"] = "data/large-" + index + ".json",
                    ["mediaType"] = "application/json", ["lines"] = new JsonArray(payload)
                });
            }

            batchMemory.Seed("game.html", ContainerCodec.Write(ContainerCodec.ReadCatalog(catalog.ToJsonString())));
            var batchStore = TestUserPlanner.Create(batchMemory);
            var initial = await batchStore.ReadInitialAsync();
            var includedBytes = initial.Records.Sum(record => Encoding.UTF8.GetByteCount(record.EnvelopeJson));

            Program.Check(includedBytes <= 8 * 1024 * 1024 && initial.Deferred.Count > 0, "Initial handshake bounds inline bytes and defers excess records");
            Program.Check(initial.Records.Count + initial.Deferred.Count == 10, "Initial handshake never drops records beyond its inline budget");

            foreach (var reference in initial.Deferred)
                Program.Check((await Task.FromResult(AuthoredDocumentStore.Read(ContainerCodec.Read(batchMemory.Text("game.html")!), reference.Key)))!.PayloadJson == payload, "Deferred record remains fully available through explicit read");

            memory = new MemoryProjectStorage();
            memory.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));
            records = TestUserPlanner.Create(memory);
            var small = await records.WriteAsync("user", "slot-1", "true", null);
            var smallEnvelope = JsonNode.Parse(small.Record!.EnvelopeJson)!.AsObject();

            for (var index = 0; index < 255; index++)
            {
                smallEnvelope["key"] = "count-" + index;
                memory.Seed("user/count-" + index + ".json", smallEnvelope.ToJsonString());
            }

            var writes = memory.Writes.Count;

            await InvalidAsync(() => records.WriteAsync("user", "one-too-many", "true", null));

            Program.Check(memory.Writes.Count == writes && (await records.ListAsync("user")).Count == 256, "Namespace limit rejects addition before backup or mutation");
            await InvalidAsync(() => records.WriteAsync("user", "oversized", "\"" + new string('x', 2 * 1024 * 1024) + "\"", null));

            Program.Check(memory.Writes.Count == writes, "Oversized record is rejected without side effects");

            var aggregate = new MemoryProjectStorage();

            aggregate.Seed("game.html", memory.Text("game.html")!);

            var aggregateStore = TestUserPlanner.Create(aggregate);

            await aggregateStore.ReadInitialAsync();

            for (var index = 0; index < 55; index++)
            {
                envelope["key"] = "large-" + index;
                aggregate.Seed("user/large-" + index + ".json", envelope.ToJsonString());
            }

            // Changing only the game adds 10 MiB of authored Data to 55 MiB of User saves.
            aggregate.Seed("game.html", batchMemory.Text("game.html")!);

            await InvalidAsync(() => aggregateStore.WriteAsync("user", "slot-1", "true", null));

            Program.Check(aggregate.Writes.Count == 0, "A larger Data image refreshes the aggregate quota before writing");

            aggregate.Seed("game.html", html);

            await aggregateStore.WriteAsync("user", "slot-1", "true", null);

            Program.Check(aggregate.Text("user/slot-1.json") != null, "Restoring the smaller image releases quota");

            for (var index = 55; index < 64; index++)
            {
                envelope["key"] = "large-" + index;
                aggregate.Seed("user/large-" + index + ".json", envelope.ToJsonString());
            }

            var aggregateWrites = aggregate.Writes.Count;

            await InvalidAsync(() => aggregateStore.WriteAsync("user", "slot-2", "true", null));

            Program.Check(aggregate.Writes.Count == aggregateWrites, "Aggregate private storage quota rejects before mutation");
        }

        private static async Task InvalidAsync(Func<Task> work)
        {
            try
            {
                await work();
            }
            catch (Exception error) when (error is InvalidDataException or ArgumentException)
            {
                Program.Check(true, "Expected quota rejection");

                return;
            }

            throw new InvalidOperationException(
                "Expected quota rejection.");
        }
    }
}
