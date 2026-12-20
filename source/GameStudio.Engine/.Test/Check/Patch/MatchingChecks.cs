using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class MatchingChecks
    {
        internal static async Task RunAsync()
        {
            var source = string.Concat(Enumerable.Repeat("a\n", 120000)) + "b\n";
            var needle = Enumerable.Repeat("a", 12000).Concat(new[] { "b" }).ToArray();
            var hunk = new PatchHunkDto(needle, new[] { "B" }, 3);
            var operation = new PatchOperationDto(PatchOperationKindEnum.Update, "large.txt", 1, 2, new[] { hunk });
            var expected = string.Concat(Enumerable.Repeat("a\n", 108000)) + "B\n";

            var result = await Task.Run(() => TextPatcher.ApplyV4a(source, operation)).WaitAsync(TimeSpan.FromSeconds(10));

            Program.Check(result == expected, "Repeated long prefixes use exact cancellable linear matching");
            Program.Check(TextPatcher.ApplyAider(source, hunk, "large.txt", 1) == expected, "Aider uses the same exact linear matching");
            using var cancellation = new CancellationTokenSource();

            cancellation.Cancel();
            Program.Expect<OperationCanceledException>(() => TextPatcher.ApplyAider(source, hunk, "large.txt", 1, cancellation.Token));
            Program.Expect<OperationCanceledException>(() => TextPatcher.ApplyV4a(source, operation, cancellation.Token));
            var ambiguous = new PatchHunkDto(new[] { "a", "a" }, new[] { "b" }, 3);
            Program.Check(TextPatcher.ApplyAider("a\na\na\n", ambiguous, "overlap.txt", 1) == "b\na\n",
                "Overlapping exact occurrences use the first upstream occurrence");
        }
    }
}
