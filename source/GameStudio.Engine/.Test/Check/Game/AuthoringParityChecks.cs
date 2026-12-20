using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class AuthoringParityChecks
    {
        internal static async Task RunAsync()
        {
            await FifoAndRevisionAsync();

            foreach (var finalJournal in new[] { false, true })
            {
                await InterruptedSaveAsync(finalJournal, false);

                await InterruptedSaveAsync(finalJournal, true);
            }
        }

        private static async Task FifoAndRevisionAsync()
        {
            var memory = new MemoryProjectStorage();

            memory.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));
            using var session = await ProjectSession.OpenAsync(memory);
            session.DataPlanner = TestUserPlanner.Instance;

            var jobs = new[]
            {
                session.WriteAuthoredAsync("a", "{\"schemaVersion\":1}", null),
                session.WriteAuthoredAsync("a", "{\"schemaVersion\":2}", null),
                session.WriteAuthoredAsync("c", "{\"v\":3}", null)
            };

            await jobs[0];

            await ConflictAsync(jobs[1]);

            await jobs[2];
            var original = jobs[0].Result.Record!;

            Program.Check((await session.ReadHistoryAsync()).Count == 2, "Authored FIFO accepts independent bookends around a stale save");
            var patch = "*** Begin Patch\n*** Update File: data/a.json\n@@\n-{\"schemaVersion\":1}\n+{\"schemaVersion\":2}\n*** End Patch\n";

            await session.ApplyAsync("diff-schema", patch);

            await ConflictAsync(session.WriteAuthoredAsync("a", "{\"schemaVersion\":1}", original.Revision));
            var current = (await session.ReadAuthoredAsync()).Single(record => record.Key == "a");

            Program.Check(current.PayloadJson == "{\"schemaVersion\":2}" && current.Revision != original.Revision, "AI-authored source edits invalidate editor revisions without a global source gate");
            await session.WriteAuthoredAsync("a", null, current.Revision, delete: true);
            var recreated = await session.WriteAuthoredAsync("a", "{\"schemaVersion\":2}", null);

            Program.Check(recreated.Record!.Revision != current.Revision, "Delete/recreate generates a fresh authored UID/revision");
            await ConflictAsync(session.WriteAuthoredAsync("a", "{}", current.Revision));
        }

        private static async Task InterruptedSaveAsync(bool finalJournal, bool hosted)
        {
            var memory = new MemoryProjectStorage();
            var original = ContainerCodec.Write(ContainerChecks.Fixture());

            memory.Seed("game.html", original);
            var privateRecords = TestUserPlanner.Create(memory);

            await privateRecords.WriteAsync("user", "slot-1", "{\"level\":9}", null);
            using var session = await ProjectSession.OpenAsync(memory);
            session.DataPlanner = TestUserPlanner.Instance;
            var journals = 0;

            if (finalJournal)
            {
                memory.BeforeWrite = path =>
                {
                    if (path.StartsWith("state/applied/", StringComparison.Ordinal) && ++journals == 2)
                        throw new IOException(
                            "Injected final authored journal failure.");
                };
            }
            else
            {
                memory.FailGameWrite = 1;
            }

            try
            {
                await session.WriteAuthoredAsync("layout", "{\"x\":3}", null);
                throw new InvalidOperationException(
                    "Expected interrupted authored save.");
            }
            catch (ProjectMutationException error)
            {
                Program.Check(error.Result.Outcome == MutationOutcomeEnum.RecoveryRequired, "Authored write/final-journal failure retains recovery rather than claiming rollback");
            }

            Program.Check((memory.Text("game.html") == original) == (finalJournal == false), "Authored recovery covers both sides of source replacement");
            Program.Check(memory.Text("state/transition.xml") != null, "Interrupted authored save retains its intent");
            memory.BeforeWrite = null;
            if (hosted)
            {
                if (finalJournal == false)
                {
                    memory.FailGameWrite = 2;

                    try
                    {
                        await session.RecoverAuthoredPublicationAsync();
                        throw new InvalidOperationException(
                            "Expected another failed replacement during readback.");
                    }
                    catch (IOException)
                    {
                        Program.Check(memory.Text("game.html") == original, "Failed recovery keeps the original game");
                    }
                }

                Program.Check(await session.RecoverAuthoredPublicationAsync(), "Hosted readback verifies the interrupted commit");
                Program.Check(await session.RecoverAuthoredPublicationAsync() == false, "Repeated readback cannot repeat the commit");
                var saved = (await session.ReadAuthoredAsync()).Single(item => item.Key == "layout");
                Program.Check(saved.PayloadJson == "{\"x\":3}" && (await session.ReadHistoryAsync()).Count == 1,
                    "Only the pending edit was committed");

                await session.WriteAuthoredAsync("layout", "{\"x\":4}", saved.Revision);
                var newer = (await session.ReadAuthoredAsync()).Single(item => item.Key == "layout");
                Program.Check(newer.PayloadJson == "{\"x\":4}" && (await session.ReadHistoryAsync()).Count == 2,
                    "The next edit saves once against the recovered revision");

                return;
            }

            await session.CloseAsync();
            using var reopened = await ProjectSession.OpenAsync(memory);
            var applying = (await reopened.ReadHistoryAsync()).Single();
            Program.Check(applying.Kind == "data" && applying.State == HistoryStateEnum.Applied,
                "Startup recovery preserves authored history identity and finishes the save");
            await reopened.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { applying.Name });
            Program.Check(memory.Text("game.html") == original, "Recovered authored save undoes to exact original HTML");
            Program.Check((await privateRecords.ReadAsync("user", "slot-1"))!.PayloadJson == "{\"level\":9}",
                "Authored recovery preserves private progress");
            Program.Check((await reopened.ReadHistoryDetailAsync(applying.Name)) != null,
                "Recovered authored save retains its full undoable history");
        }

        private static async Task ConflictAsync(Task task)
        {
            try
            {
                await task;
            }
            catch (RecordConflictException)
            {
                Program.Check(true, "Stale authored revision rejected");

                return;
            }

            throw new InvalidOperationException(
                "Expected authored revision conflict.");
        }
    }
}
