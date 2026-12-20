using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class CanonicalDataWriterChecks
    {
        internal static async Task RunAsync()
        {
            var root = ContainerChecks.Fixture().CopyCatalog();
            root["custom"] = new JsonObject { ["unicode"] = "雪 😀 <tag>" };
            var entries = root["entries"]!.AsArray();

            entries.Add(new JsonObject
            {
                ["uid"] = "uid_data_test",
                ["path"] = "data/layout.json",
                ["mediaType"] = "application/json",
                ["custom"] = new JsonObject { ["lines"] = "preserved" },
                ["lines"] = ContainerCodec.Lines("{\"x\":0}\n")
            });

            var html = ContainerCodec.WriteCatalog(root);
            var container = ContainerCodec.Read(html);
            Program.Check(container.PublicationHash != null, "Only a canonical writer result carries Data section proof");
            var initial = html;

            foreach (var json in new[] { "{\"x\":1,\"text\":\"雪 😀 <script>\\n\\\"\\\\\"}", "null", "[]", "{\"10\":1,\"2\":2,\"nested\":[true,null,{}]}" })
            {
                var previous = AuthoredDocumentStore.Read(container, "layout");

                var (prepared, record) = await DataSavePlan.PrepareAsync(TestUserPlanner.Instance, container, "layout",
                    json, previous!.Revision, new EngineIdentitySource(), CancellationToken.None);

                var plan = prepared!;

                var oracle = ContainerCodec.WriteUncached(plan.Container);
                Program.Check(plan.Html == oracle, "Data section replacement is byte-identical to the full uncached canonical writer");
                Program.Check(ContainerCodec.ReadUncached(plan.Html).CatalogJson == plan.Container.CatalogJson,
                    "Incremental catalog matches a fresh independent structural read");
                Program.Check(record!.Revision == AuthoredDocumentStore.Read(ContainerCodec.ReadUncached(plan.Html), "layout")!.Revision,
                    "Carried normalized Data record has the independently derived revision");
                Program.Check(container.Resources.Where(item => item.Path != "data/layout.json")
                    .All(item => plan.Container.Resources.Single(updated => updated.Path == item.Path).Text == item.Text),
                    "Every unchanged resource remains exact");
                Program.Check(ContainerCodec.ReadUncached(initial).CatalogJson != plan.Container.CatalogJson,
                    "Earlier immutable containers are unchanged");
                html = plan.Html;
                container = plan.Container;
            }

            Program.Check(ContainerCodec.ReadUncached(html).PublicationHash == null,
                "Reading arbitrary HTML cannot mint canonical writer proof");
            var storage = new MemoryProjectStorage();
            storage.Seed("game.html", html);
            using var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;
            var current = (await session.ReadAuthoredAsync()).Single();
            var saved = await session.WriteAuthoredAsync("layout", "{\"saved\":1}", current.Revision);
            ValidationReuse.Clear();

            var next = await session.WriteAuthoredAsync("layout", "{\"saved\":2}", saved.Record!.Revision);
            Program.Check(next.Record!.PayloadJson == "{\"saved\":2}", "Session-owned exact source proof survives global cache eviction");
            var foreign = ContainerCodec.Read(storage.Text("game.html")!).CopyCatalog();
            foreign["foreign"] = foreign["custom"]!.DeepClone();
            foreign.Remove("custom");
            var external = ContainerCodec.WriteCatalog(foreign);
            Program.Check(external != storage.Text("game.html"), "External tampering changes actual bytes independently of container encoding");
            storage.Seed("game.html", external);

            var rejected = false;

            try
            {
                await session.WriteAuthoredAsync("layout", "{}", next.Record.Revision);
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }

            Program.Check(rejected && storage.Text("game.html") == external,
                "Exact external source changes invalidate the save plan without overwriting them");

            var memory = new MemoryProjectStorage();
            memory.Seed("game.html", initial);
            var gate = new AcceptedSaveStorage(memory, "game.html");
            using var acceptedSession = await ProjectSession.OpenAsync(gate);
            acceptedSession.DataPlanner = TestUserPlanner.Instance;
            using var cancellation = new CancellationTokenSource();

            var acceptance = acceptedSession.WriteAuthoredAsync("layout", "{\"x\":5}",
                AuthoredDocumentStore.Read(ContainerCodec.Read(initial), "layout")!.Revision,
                cancellation: cancellation.Token);

            try
            {
                await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Program.Check(!acceptance.IsCompleted, "Save cannot finish before replacement");
                cancellation.Cancel();
                gate.Release.TrySetResult(true);

                await acceptance;
                Program.Check((await acceptedSession.ReadAuthoredAsync()).Single().PayloadJson == "{\"x\":5}",
                    "Caller cancellation after commit admission cannot cancel durable save publication");
            }
            finally
            {
                gate.Release.TrySetResult(true);
            }

            foreach (var target in new[] { "base", "game", "prepared" })
                await RejectAlteredStagingAsync(target);
        }

        private static async Task RejectAlteredStagingAsync(string target)
        {
            var memory = new MemoryProjectStorage();
            var html = ContainerCodec.Write(ContainerChecks.Fixture());
            memory.Seed("game.html", html);
            using var session = await ProjectSession.OpenAsync(memory);
            session.DataPlanner = TestUserPlanner.Instance;
            var changed = false;
            string? foreignGame = null;

            void Tamper(string path)
            {
                if (changed || path.StartsWith("state/applied/diff-authored-", StringComparison.Ordinal) == false)
                    return;

                changed = true;

                var destination = target == "base"
                    ? "state/base.html"
                    : target == "game"
                        ? "game.html"
                        : path;

                var original = memory.Text(destination)!;
                var chars = original.ToCharArray();
                chars[chars.Length / 2] ^= (char)1;
                memory.Seed(destination, new string(chars));
                foreignGame = memory.Text("game.html");
            }

            memory.AfterWrite = Tamper;
            var acknowledged = false;
            var rejected = false;

            try
            {
                await session.WriteAuthoredAsync("layout", "{\"x\":1}", null);
                acknowledged = true;
            }
            catch (ProjectMutationException)
            {
                rejected = true;
            }

            var preparation = await memory.ListAsync("state/applied");
            Program.Check(changed && rejected && acknowledged == false
                && memory.Text("game.html") == foreignGame && preparation.Count == 1,
                "Fresh acceptance checks reject " + target + " tampering after preflight, preserving game and preparation evidence");
        }
    }
}
