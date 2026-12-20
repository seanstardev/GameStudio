using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class AuthoredReceiptChecks
    {
        internal static async Task RunAsync()
        {
            await WaitForDurabilityAsync();

            await RejectInvalidPreparationAsync();

            await CommitAndRecoveryAsync();

            await PublicationFailureAsync();

            await ClosingAsync();
        }

        private static MemoryProjectStorage Storage()
        {
            var memory = new MemoryProjectStorage();
            memory.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));

            return memory;
        }

        private static async Task WaitForDurabilityAsync()
        {
            var memory = Storage();
            var storage = new AcceptedSaveStorage(memory, "state/transition.xml");
            using var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;
            var write = session.WriteAuthoredAsync("layout", "{\"x\":1}", null);

            try
            {
                await storage.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Program.Check(write.IsCompleted == false, "No receipt before the durable transition manifest");
                Program.Check(memory.Text("state/stage.xml") != null, "Staged XML alone cannot acknowledge a save");
            }
            finally
            {
                storage.Release.TrySetResult(true);
            }

            var receipt = await write;
            var unchanged = await session.WriteAuthoredAsync("layout", "{\"x\":1}", receipt.Record!.Revision);

            Program.Check(unchanged.Saved == false && (await session.ReadHistoryAsync()).Count == 1,
                "Unchanged write does not create a transaction or History entry");
            await RejectAsync<RecordConflictException>(() => session.WriteAuthoredAsync("layout", "{}", "stale"));

            Program.Check(memory.Text("state/transition.xml") == null, "Stale rejection leaves no accepted save intent");
            var deleted = await session.WriteAuthoredAsync("layout", null, receipt.Record!.Revision, delete: true);

            Program.Check(deleted.Saved && deleted.Deleted && deleted.Record == null && (await session.ReadAuthoredAsync()).Count == 0,
                "Accepted deletion preserves the existing Data delete semantics");
        }

        private static async Task RejectInvalidPreparationAsync()
        {
            var memory = Storage();
            var before = memory.Text("game.html");
            var storage = new AcceptedSaveStorage(memory, "state/transition.xml") { CorruptStage = true };
            using var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;
            var write = session.WriteAuthoredAsync("layout", "{}", null);
            await storage.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            storage.Release.TrySetResult(true);

            await RejectAsync<ProjectMutationException>(() => write);

            Program.Check(memory.Text("game.html") == before && memory.Text("state/transition.xml") != null,
                "Corrupt staged content is rejected before success, without overwriting source or deleting evidence");
        }

        private static async Task CommitAndRecoveryAsync()
        {
            var memory = Storage();
            var before = memory.Text("game.html");
            var storage = new AcceptedSaveStorage(memory, "game.html");
            using var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;
            var write = session.WriteAuthoredAsync("layout", "{\"x\":3}", null);

            try
            {
                await storage.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Program.Check(!write.IsCompleted, "Save waits for blocked HTML publication");
                Program.Check(memory.Text("game.html") == before && memory.Text("state/transition.xml") != null,
                    "Staged payload is recoverable while old HTML remains on disk");
                Program.Expect<InvalidOperationException>(() => session.AssertCheckpointIdle());
                var capture = session.CaptureSourceAsync();
                var history = session.ReadHistoryAsync();
                await Task.Delay(30);
                Program.Check(capture.IsCompleted == false && history.IsCompleted == false,
                    "Source and History reads wait behind the save lease");

                var frozen = await CopyAsync(memory);
                await VerifyWorkspaceRecoveryAsync(await CopyAsync(memory));
                using var restarted = await ProjectSession.OpenAsync(frozen);
                var record = (await restarted.ReadAuthoredAsync()).Single();
                Program.Check(record.PayloadJson == "{\"x\":3}",
                    "Restart recovers the exact staged payload using unchanged XML");
                var rows = await restarted.ReadHistoryAsync();
                var after = frozen.Text("game.html");
                Program.Check(rows.Count == 1 && rows[0].State == HistoryStateEnum.Applied,
                    "Recovery publishes exactly one accepted History entry");
                await restarted.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows[0].Name });

                Program.Check(frozen.Text("game.html") == before, "Recovered receipt has exact Undo");
                await restarted.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { rows[0].Name });

                Program.Check(frozen.Text("game.html") == after, "Recovered receipt has exact Redo");
                Program.Check(frozen.Text("state/stage.xml") == null && frozen.Text("state/transition.xml") == null,
                    "Recovered completion removes both existing temporary XML files");
                storage.Release.TrySetResult(true);
                var written = await write;
                Program.Check(written.Saved && written.Record!.Revision == record.Revision, "Completed revision matches recovery");

                await Task.WhenAll(capture, history);
                Program.Check((await session.ReadAuthoredAsync()).Single().Revision == record.Revision,
                    "Normal completion agrees with restart recovery");
            }
            finally
            {
                storage.Release.TrySetResult(true);
                await session.CloseAsync();
            }
        }

        private static async Task VerifyWorkspaceRecoveryAsync(MemoryProjectStorage snapshot)
        {
            using var fixture = new WorkspaceFixture();
            await fixture.Workspace.CreateAsync("Recovery", fixture.Game);
            var storage = new FaultWorkspaceStorage(fixture.Root) { ProjectOverride = snapshot };
            var workspace = new ProjectWorkspace(storage, new EngineIdentitySource());
            using var opened = await workspace.OpenAsync("Recovery");

            try
            {
                var source = await opened.Session.CaptureSourceAsync();
                Program.Check(opened.InitialSourceHash == source.SourceHash,
                    "Workspace accepts verified startup recovery and exposes its resulting source identity");
                Program.Check((await opened.Session.ReadHistoryAsync()).Count == 1,
                    "Workspace opening recovers one durable accepted Data change");
            }
            finally
            {
                await opened.CloseAsync();
            }
        }

        private static async Task PublicationFailureAsync()
        {
            var memory = Storage();
            var storage = new AcceptedSaveStorage(memory, "game.html") { Fail = true };
            using var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;
            var save = session.WriteAuthoredAsync("layout", "{\"x\":7}", null);
            storage.Release.TrySetResult(true);

            await RejectAsync<ProjectMutationException>(() => save);

            await RejectAsync<InvalidOperationException>(() => session.CaptureSourceAsync());

            await session.CloseAsync();
            Program.Check(memory.Text("state/transition.xml") != null, "Failed write preserves durable recovery evidence");
            using var reopened = await ProjectSession.OpenAsync(memory);
            Program.Check((await reopened.ReadAuthoredAsync()).Single().PayloadJson == "{\"x\":7}",
                "Reopen repairs failed publication without losing the staged data");
        }

        private static async Task ClosingAsync()
        {
            var memory = Storage();
            var storage = new AcceptedSaveStorage(memory, "game.html");
            using var session = await ProjectSession.OpenAsync(storage);
            session.DataPlanner = TestUserPlanner.Instance;
            var save = session.WriteAuthoredAsync("layout", "{}", null);
            await storage.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var closing = session.CloseAsync();

            try
            {
                Program.Check(closing.IsCompleted == false, "Close drains accepted HTML publication rather than releasing the writer");
            }
            finally
            {
                storage.Release.TrySetResult(true);
            }

            await closing;

            await save;
            using var reopened = await ProjectSession.OpenAsync(memory);
            Program.Check((await reopened.ReadHistoryAsync()).Count == 1, "Drained close preserves exactly one Data record");
        }

        private static async Task<MemoryProjectStorage> CopyAsync(MemoryProjectStorage source)
        {
            var copy = new MemoryProjectStorage();
            foreach (var path in new[] { "game.html", "state/base.html", "state/stage.xml", "state/transition.xml" })
            {
                var text = source.Text(path);
                if (text != null)
                    copy.Seed(path, text);
            }

            foreach (var folder in new[] { "state/applied", "state/redo" })
            foreach (var name in await source.ListAsync(folder))
                copy.Seed(folder + "/" + name, source.Text(folder + "/" + name)!);

            return copy;
        }

        private static async Task RejectAsync<T>(Func<Task> operation) where T : Exception
        {
            try
            {
                await operation();
            }
            catch (T)
            {
                Program.Check(true, "Expected accepted-save rejection: " + typeof(T).Name);

                return;
            }

            throw new InvalidOperationException(
                "Expected " + typeof(T).Name);
        }
    }
}
