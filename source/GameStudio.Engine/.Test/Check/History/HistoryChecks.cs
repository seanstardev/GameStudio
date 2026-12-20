using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class HistoryChecks
    {
        internal static async Task RunAsync()
        {
            await RedoStackChecks.RunAsync();

            await ExactHistoryAsync();

            await FailureRecoveryAsync(false);

            await FailureRecoveryAsync(true);

            await StalePreparationAsync();

            await PartialRangeAsync();

            await ClosePreparedAsync();

            await ActivityAdmissionAsync();
        }

        private static MemoryProjectStorage Storage()
        {
            var storage = new MemoryProjectStorage();

            storage.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));
            storage.Seed("user/progress.json", "private progress");

            return storage;
        }

        private static string Patch(string before, string after)
            => "*** Begin Patch\n*** Update File: x.js\n@@\n-" + before + "\n+" + after + "\n*** End Patch\n";

        private static async Task ExactHistoryAsync()
        {
            var storage = Storage();
            var original = storage.Text("game.html");
            using var session = await ProjectSession.OpenAsync(storage);

            using (var prepared = await session.PreparePatchAsync("diff-one", Patch("b", "B"),
                agent: new HistoryAgentDto("Original agent", "fixture", "https://history-agent.invalid/", "favicon")))
                await prepared.CommitAsync();
            var first = storage.Text("game.html");

            await session.ApplyAsync("diff-two", Patch("c", "C"));
            var second = storage.Text("game.html");
            var rows = await session.ReadHistoryAsync();
            Program.Check(rows.Single(row => row.DiffId == "diff-one").Agent?.Name == "Original agent"
                && rows.Single(row => row.DiffId == "diff-two").Agent == null, "History retains explicit agent attribution and leaves unattributed updates unknown");
            var details = await session.ReadHistoryDetailAsync("diff-one.xml");
            Program.Check(details?.Entry.Agent?.Url == "https://history-agent.invalid/" && details.Entry.Agent.Id == "fixture",
                "History details retain the agent snapshot used for artwork independently of current settings");
            var undo = HistoryQuery.Range(rows, HistoryDirectionEnum.Undo, "diff-one.xml");

            Program.Check(undo.SequenceEqual(new[] { "diff-two.xml", "diff-one.xml" }), "Undo selects exact newest-first inclusive range");
            var result = await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, undo);

            Program.Check(result.Completed == 2 && result.Outcome == MutationOutcomeEnum.Committed, "Undo range confirms both steps");
            Program.Check(storage.Text("game.html") == original, "Undo restores original complete bytes");
            var duplicate = await session.ApplyAsync("diff-one", Patch("b", "B"));

            Program.Check(duplicate.Outcome == MutationOutcomeEnum.AlreadyReceived && storage.Text("game.html") == original, "Previously undone patch is not replayed");
            await ExpectAsync<InvalidOperationException>(() => session.ApplyAsync("diff-one", Patch("b", "different")));
            rows = await session.ReadHistoryAsync();
            var redo = HistoryQuery.Range(rows, HistoryDirectionEnum.Redo, "diff-two.xml");

            Program.Check(redo.SequenceEqual(new[] { "diff-one.xml", "diff-two.xml" }), "Redo follows exact recovery chain");
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, redo);

            Program.Check(storage.Text("game.html") == second && first != second, "Redo restores last complete image");
            Program.Check((await session.ReadHistoryAsync()).Single(row => row.DiffId == "diff-one").Agent?.Name == "Original agent",
                "Undo, replay suppression and Redo preserve the original agent attribution");
            Program.Check(storage.Text("user/progress.json") == "private progress", "History never changes player progress");
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { "diff-two.xml" });

            await session.ApplyAsync("diff-three", Patch("c", "d"));
            rows = await session.ReadHistoryAsync();

            Program.Check(HistoryQuery.Redo(rows) == null, "New commit disables obsolete Redo");
            Program.Check(rows.Count == 2 && (await storage.ListAsync("state/applied")).Count == 2
                && storage.Writes.All(path => path.Contains("retained", StringComparison.Ordinal) == false),
                "New commit deletes the obsolete continuation and keeps applied history linear");
            await session.CloseAsync();
            using var reopened = await ProjectSession.OpenAsync(storage);
            Program.Check((await reopened.ReadHistoryAsync()).Single(row => row.DiffId == "diff-one").Agent?.Name == "Original agent",
                "Agent attribution survives a fresh project session");
        }

        private static async Task FailureRecoveryAsync(bool afterWrite)
        {
            var storage = Storage();
            var original = storage.Text("game.html");
            storage.FailGameWrite = 1;
            storage.FailAfterWrite = afterWrite;
            using var session = await ProjectSession.OpenAsync(storage);
            var failure = await ExpectAsync<ProjectMutationException>(() => session.ApplyAsync("diff-failure", Patch("b", "B")));

            Program.Check(failure.Result.Outcome == MutationOutcomeEnum.RecoveryRequired, "Unconfirmed write is recoverable, never a syntax rejection");
            Program.Check(storage.Text("state/transition.xml") != null, "Interrupted commit retains durable intent");
            Program.Check((storage.Text("game.html") == original) == (afterWrite == false), "Failure covers both sides of game replacement");
            await ExpectAsync<InvalidOperationException>(() => session.ApplyAsync("diff-later", Patch("a", "A")));

            await session.CloseAsync();
            using var reopened = await ProjectSession.OpenAsync(storage);
            Program.Check((await reopened.ReadHistoryAsync()).Single().State == HistoryStateEnum.Applied,
                "Startup finishes the admitted commit before exposing the game");
            await reopened.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { "diff-failure.xml" });
            Program.Check(storage.Text("game.html") == original, "Recovered commit can be undone exactly");
        }

        private static async Task StalePreparationAsync()
        {
            var storage = Storage();
            using var session = await ProjectSession.OpenAsync(storage);
            using var prepared = await session.PreparePatchAsync("diff-stale", Patch("b", "B"));
            var external = storage.Text("game.html") + "\n<!-- external change -->";

            storage.Seed("game.html", external);
            var failure = await ExpectAsync<ProjectMutationException>(() => prepared.CommitAsync());

            Program.Check(failure.Result.Outcome == MutationOutcomeEnum.NotApplied, "Stale preparation reports no admitted replacement");
            Program.Check(storage.Text("game.html") == external && storage.Writes.All(path => path == "state/base.html"), "Stale preparation never overwrites external source");
        }

        private static async Task PartialRangeAsync()
        {
            var storage = Storage();
            var original = storage.Text("game.html");
            using var session = await ProjectSession.OpenAsync(storage);

            await session.ApplyAsync("diff-one", Patch("b", "B"));

            await session.ApplyAsync("diff-two", Patch("c", "C"));
            storage.FailGameWrite = 4;

            var failure = await ExpectAsync<ProjectMutationException>(() => session.ChangeHistoryAsync(
                HistoryDirectionEnum.Undo, new[] { "diff-two.xml", "diff-one.xml" }));

            Program.Check(failure.Result.Completed == 1 && failure.Result.Total == 2, "Partial range reports exact committed step count");
            Program.Check(storage.Text("state/transition.xml") != null, "Failed range step retains recovery intent");
            await session.CloseAsync();
            using var reopened = await ProjectSession.OpenAsync(storage);
            Program.Check((await reopened.ReadHistoryAsync()).All(row => row.State == HistoryStateEnum.Undone),
                "Startup finishes the admitted second undo step");
            Program.Check(storage.Text("game.html") == original, "Partial range recovery restores exact baseline");
        }

        private static async Task ClosePreparedAsync()
        {
            var storage = Storage();
            var session = await ProjectSession.OpenAsync(storage);
            var prepared = await session.PreparePatchAsync("diff-unused", Patch("b", "B"));

            await session.CloseAsync();

            await prepared.Completion;

            Program.Check(storage.Writes.All(path => path == "state/base.html"), "Close releases unused preparation without committing");
            await ExpectAsync<ObjectDisposedException>(() => session.ReadHistoryAsync());
            using var lease = await storage.AcquireMutationAsync();

            Program.Check(lease.Completion.IsCompleted == false, "Closed session releases borrowed storage writer");
        }

        private static async Task ActivityAdmissionAsync()
        {
            var storage = Storage();
            using var session = await ProjectSession.OpenAsync(storage);
            using var other = await ProjectSession.OpenAsync(Storage());
            var activity = session.StartActivity();

            await session.ApplyAsync("diff-active", Patch("b", "B"));

            await ExpectAsync<InvalidOperationException>(() => session.PrepareHistoryAsync(
                HistoryDirectionEnum.Undo, new[] { "diff-active.xml" }));
            using var otherActivity = other.StartActivity();

            Program.Check(otherActivity != null, "Activity admission is independent between games");
            activity.Dispose();
            activity.Dispose();
            using var prepared = await session.PrepareHistoryAsync(HistoryDirectionEnum.Undo, new[] { "diff-active.xml" });

            Program.Expect<InvalidOperationException>(() => session.StartActivity());
            await prepared.CommitAsync();
            using var next = session.StartActivity();

            Program.Check(true, "History release admits new activity and idempotent disposal keeps count correct");
            await ExpectAsync<InvalidOperationException>(() => session.PrepareHistoryAsync(
                HistoryDirectionEnum.Redo, new[] { "diff-active.xml" }));
            next.Dispose();
            using var afterRejection = session.StartActivity();

            Program.Check(afterRejection != null, "Failed history admission does not leave reservation stuck");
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

            throw new InvalidOperationException(
                "Expected " + typeof(T).Name);
        }
    }
}
