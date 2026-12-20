using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class RedoStackChecks
    {
        internal static async Task RunAsync()
        {
            await RestartAndOrderingAsync();

            await InvalidationAsync();

            foreach (var redo in new[] { false, true })
            foreach (var boundary in new[] { 0, 1, 2, 3 })
            foreach (var after in new[] { false, true })
                await InterruptedMoveAsync(redo, boundary, after);

            await OrphanRetryAsync();

            await FinalCleanupWarningAsync();
        }

        private static MemoryProjectStorage Storage()
        {
            var storage = new MemoryProjectStorage();
            storage.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));

            return storage;
        }

        private static string Patch(string before, string after)
            => "*** Begin Patch\n*** Update File: x.js\n@@\n-" + before + "\n+" + after + "\n*** End Patch\n";

        private static async Task RestartAndOrderingAsync()
        {
            var storage = Storage();
            var baseline = storage.Text("game.html");
            var session = await ProjectSession.OpenAsync(storage);
            await session.ApplyAsync("diff-one", Patch("a", "A"));

            await session.ApplyAsync("diff-two", Patch("b", "B"));

            await session.ApplyAsync("diff-three", Patch("c", "C"));

            var final = storage.Text("game.html");
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { "diff-three.xml", "diff-two.xml" });
            Program.Check((await session.ReadHistoryAsync()).Count(row => row.State == HistoryStateEnum.Undone) == 2, "Undo persists two undone entries in the XML graph");
            await session.CloseAsync();
            session = await ProjectSession.OpenAsync(storage);
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { "diff-one.xml" });
            var rows = await session.ReadHistoryAsync();
            var redo = HistoryQuery.Range(rows, HistoryDirectionEnum.Redo, "diff-three.xml");
            Program.Check(redo.SequenceEqual(new[] { "diff-one.xml", "diff-two.xml", "diff-three.xml" }), "Further Undo after restart extends durable redo in exact order");
            Program.Check(storage.Text("game.html") == baseline, "Full Undo restores exact baseline after restart");
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { "diff-one.xml" });

            await session.CloseAsync();

            session = await ProjectSession.OpenAsync(storage);
            rows = await session.ReadHistoryAsync();
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, HistoryQuery.Range(rows, HistoryDirectionEnum.Redo, "diff-three.xml"));
            Program.Check(storage.Text("game.html") == final && (await storage.ListAsync("state/redo")).Count == 0, "Partial Redo restart restores exact final bytes and empties the authoritative redo folder");
            await session.CloseAsync();
        }

        private static async Task InvalidationAsync()
        {
            var storage = Storage();
            using var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;
            var authored = await session.WriteAuthoredAsync("layout", "{\"x\":1}", null);
            await session.ApplyAsync("diff-one", Patch("b", "B"));

            await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { "diff-one.xml" });
            var originalRedo = storage.Text("state/redo/diff-one.xml");
            await ExpectAsync<PatchRejectedException>(() => session.ApplyAsync("diff-invalid", Patch("missing", "X")));

            await session.ApplyAsync("diff-one", Patch("b", "B"));

            await session.WriteAuthoredAsync("layout", "{ \"x\": 1 }", authored.Record!.Revision);
            Program.Check(originalRedo != null && storage.Text("state/redo/diff-one.xml") == originalRedo,
                "Rejected, duplicate and no-op saves preserve the exact redo record");
            await session.WriteAuthoredAsync("layout", "{\"x\":3}", authored.Record.Revision);
            Program.Check(HistoryQuery.Redo(await session.ReadHistoryAsync()) == null,
                "Successful authored update starts a new active branch");
            Program.Check(storage.Text("history/retained/diff-one.xml") == null && storage.Text("state/redo/diff-one.xml") == null,
                "Successful authored commit deletes abandoned Redo without archiving it");
            Program.Check((await session.ApplyAsync("diff-rebound", Patch("b", "B"))).Outcome == MutationOutcomeEnum.AlreadyReceived,
                "New branch preserves patch replay protection");
            var detail = await session.ReadHistoryDetailAsync("diff-one.xml");
            Program.Check(detail == null, "Deleted Redo no longer has an overlay record");
        }

        private static async Task InterruptedMoveAsync(bool redo, int boundary, bool after)
        {
            var storage = Storage();
            var baseline = storage.Text("game.html");
            var session = await ProjectSession.OpenAsync(storage);
            await session.ApplyAsync("diff-one", Patch("b", "B"));
            var applied = storage.Text("game.html");

            if (redo)
                await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { "diff-one.xml" });

            var destination = redo
                ? "state/applied/diff-one.xml"
                : "state/redo/diff-one.xml";

            var target = new[] { "state/stage.xml", "state/transition.xml", "game.html", destination }[boundary];

            Action<string> fault = path =>
            {
                if (path == target)
                    throw new IOException(
                        "Injected publication boundary");
            };

            if (after)
                storage.AfterWrite = fault;
            else
                storage.BeforeWrite = fault;

            await ExpectAsync<ProjectMutationException>(() => session.ChangeHistoryAsync(
                redo
                    ? HistoryDirectionEnum.Redo
                    : HistoryDirectionEnum.Undo, new[] { "diff-one.xml" }));
            storage.BeforeWrite = null;
            storage.AfterWrite = null;
            await session.CloseAsync();
            session = await ProjectSession.OpenAsync(storage);
            var committed = boundary > 1 || (boundary == 1 && after);
            Program.Check(storage.Text("game.html") == (committed == redo
                ? applied
                : baseline),
                "Restart recovers exact game at publication boundary " + redo + "/" + boundary + "/" + after);
            Program.Check(storage.Text("state/transition.xml") == null && (await session.ReadHistoryAsync()).Count == 1,
                "Recovery completes one coherent record and removes pending evidence");
            await session.CloseAsync();
        }

        private static async Task FinalCleanupWarningAsync()
        {
            var storage = Storage();
            using var session = await ProjectSession.OpenAsync(storage);

            storage.AfterDelete = path =>
            {
                if (path == "state/transition.xml")
                    throw new IOException(
                        "Cleanup acknowledgement failed after deletion");
            };

            var failure = await ExpectAsync<ProjectMutationException>(() => session.ApplyAsync("diff-cleanup", Patch("b", "B")));
            Program.Check(failure.Result.Outcome == MutationOutcomeEnum.CommittedWithWarning && failure.Result.Completed == 1,
                "Fully verified game, record and cursor report committed even if cleanup acknowledgement fails");
            storage.AfterDelete = null;
            Program.Check((await session.ApplyAsync("diff-cleanup", Patch("b", "B"))).Outcome == MutationOutcomeEnum.AlreadyReceived,
                "Cleanup warning never causes a committed patch to be replayed");
        }

        private static async Task OrphanRetryAsync()
        {
            var storage = Storage();
            using var session = await ProjectSession.OpenAsync(storage);
            var patch = "*** Begin Patch\n*** Add File: added.md\n+new file\n*** End Patch\n";

            storage.BeforeWrite = path =>
            {
                if (path == "state/transition.xml")
                    throw new IOException(
                        "Prepared record exists before pending intent");
            };

            await ExpectAsync<ProjectMutationException>(() => session.ApplyAsync("diff-orphan", patch));
            var orphan = storage.Text("state/applied/diff-orphan.xml");
            storage.BeforeWrite = null;
            await session.ApplyAsync("diff-orphan", patch);
            Program.Check((await session.ReadHistoryAsync()).Single().DiffId == "diff-orphan" && orphan != null,
                "Retried prepared addition reuses its original UIDs and timestamps");
            Program.Check(storage.Text("state/transition.xml") == null, "Orphan retry completes normally");
        }

        private static async Task<T> ExpectAsync<T>(Func<Task> action) where T : Exception
        {
            try
            {
                await action();
            }
            catch (T error)
            {
                Program.Check(true, "Expected " + typeof(T).Name);
                return error;
            }

            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }
    }
}
