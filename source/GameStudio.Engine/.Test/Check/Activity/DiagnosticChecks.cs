using System;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class DiagnosticChecks
    {
        internal static async Task RunAsync()
        {
            var diagnostics = new OperationDiagnostics();
            using var scope = diagnostics.Begin("source-apply", "private/path?secret");

            Program.Expect<InvalidOperationException>(() => diagnostics.Begin("nested"));
            using var stage = scope.StartStage("write-game", TimeSpan.FromMilliseconds(1));
            await Task.Delay(30);
            stage.Complete();
            scope.Finish("completed");
            var events = diagnostics.Drain();

            Program.Check(events.Count(item => item.Event == "still-waiting") == 1, "Slow stage emits one observation without releasing operation");
            Program.Check(events.Last().Event == "completed" && events.Last().Stage == "operation", "Operation retains scope until actual completion");
            Program.Check(events.Select(item => item.OperationId).Distinct().Count() == 1 && events.All(item => item.Reference == ""), "Diagnostic identity stays coherent and rejects unsafe reference text");
            var bounded = diagnostics.Begin("bounded");

            for (var index = 0; index < 300; index++)
            {
                using var step = bounded.StartStage("read-history");
                step.Complete();
            }

            bounded.Finish("completed");
            events = diagnostics.Drain();

            Program.Check(events.Count <= 513 && events.Last().Suppressed > 0 && events.Last().Event == "completed", "Per-operation diagnostic limit always retains terminal outcome");
            var storage = new MemoryProjectStorage();

            storage.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));
            using var session = await ProjectSession.OpenAsync(storage);

            await session.ApplyAsync("diff-observed", "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n");
            events = session.DrainDiagnostics();

            Program.Check(events.Any(item => item.Stage == "publish-xml-history"), "Real commit emits durable stage observations");
            Program.Check(events.Last().Event == "Committed", "Commit diagnostic terminal agrees with verified result");
            Program.Check(events.All(item => item.Reference == "diff-observed" && item.DurationMilliseconds >= 0), "Stage records carry bounded IDs and monotonic duration");
        }
    }
}
