using System;
using System.Diagnostics;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class LifetimeChecks
    {
        internal static async Task RunAsync()
        {
            var memory = new MemoryProjectStorage();

            memory.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));
            var storage = new BlockingStorage(memory);
            var session = await ProjectSession.OpenAsync(storage);
            var patch = "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n";
            var preparation = await session.PreparePatchAsync("diff-blocked", patch);
            var commit = preparation.CommitAsync();

            await storage.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var watch = Stopwatch.StartNew();

            session.Dispose();
            preparation.Dispose();
            var closing = session.CloseAsync();

            Program.Check(watch.Elapsed < TimeSpan.FromSeconds(1), "Dispose never waits synchronously for blocked admitted IO");
            Program.Check(closing.IsCompleted == false && preparation.Completion.IsCompleted == false, "Close and preparation completion retain the blocked admitted write");

            storage.Resume.TrySetResult(true);
            var result = await commit.WaitAsync(TimeSpan.FromSeconds(10));

            await closing.WaitAsync(TimeSpan.FromSeconds(10));

            Program.Check(result.Outcome == MutationOutcomeEnum.Committed, "Closing does not cancel or misreport an admitted source commit");
            Program.Check(preparation.Completion.IsCompletedSuccessfully, "Preparation completion drains before close finishes");
            using var next = await ProjectSession.OpenAsync(memory);

            Program.Check((await next.ReadHistoryAsync()).Count == 1, "Blocked commit releases the physical writer after completion");
            Program.Expect<ObjectDisposedException>(() => session.StartActivity());
        }
    }
}
