using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ContextFeedbackChecks
    {
        internal static void Run()
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "context-feedback-vectors.json")));
            var index = 0;
            foreach (var item in document.RootElement.EnumerateArray())
            {
                index++;
                var source = item.GetProperty("source").GetString()!;
                var feedback = item.GetProperty("kind").GetString() == "feedback";
                PatchOperationDto operation;
                if (feedback)
                {
                    var chunk = item.GetProperty("chunk");

                    var hunk = new PatchHunkDto(Lines(chunk, "search"), Array.Empty<string>(), 3,
                        endOfFile: chunk.GetProperty("eof").GetBoolean(), searchResponseLines: Numbers(chunk, "searchResponseLines"));

                    operation = new PatchOperationDto(PatchOperationKindEnum.Update, "x.txt", 1, 2, new[] { hunk });
                }
                else
                {
                    var value = item.GetProperty("operation");

                    operation = new PatchOperationDto(PatchOperationKindEnum.Update, value.GetProperty("path").GetString()!,
                        value.GetProperty("number").GetInt32(), value.GetProperty("responseLine").GetInt32(),
                        value.GetProperty("chunks").EnumerateArray().Select(Hunk));
                }
                var label = "Post-audit context vector " + index;
                if (feedback)
                {
                    Program.Check(V4aContextFeedback.Describe(TextPatcher.Rows(source), operation.Hunks[0], 0, default) == null,
                        label + " incomplete comparison evidence is omitted");
                    continue;
                }
                var upstreamResult = V4aUpstreamChecks.Reference(source, operation);
                PatchRejectedException? rejection = null;
                string? result = null;

                try
                {
                    result = TextPatcher.ApplyV4a(source, operation);
                }
                catch (PatchRejectedException error)
                {
                    rejection = error;
                }
                if (upstreamResult != null)
                {
                    Program.Check(rejection == null && result == upstreamResult,
                        label + " matches upstream fallback; frozen exact-only verdict retained as historical evidence");
                }
                else if (item.TryGetProperty("error", out var expected))
                {
                    Program.Check(rejection != null, label + " stays rejected");
                    Program.Check(rejection!.Diagnostic.Code == "search-not-found",
                        label + " rejected after upstream matching; original wording remains in the frozen fixture");
                    var diagnostic = item.GetProperty("diagnostic");
                    Program.Check(rejection.Diagnostic.Hunk == diagnostic.GetProperty("hunk").GetInt32(), label + " hunk coordinate");
                    Program.Check(rejection.Diagnostic.ResponseLine == diagnostic.GetProperty("responseLine").GetInt32(), label + " response coordinate");
                }
                else
                {
                    Program.Check(rejection == null && result == item.GetProperty("result").GetString(), label + " exact accepted text");
                }
            }
            Program.Check(index == 41, "Every captured call from the maintained context-feedback tests was replayed");
            var parsed = V4aParser.Parse("*** Begin Patch\n*** Update File: x.txt\n@@\n a\n+inserted\n-b\n+B\n*** End Patch");
            Program.Check(parsed.Operations[0].Hunks[0].SearchResponseLines.SequenceEqual(new[] { 4, 6 }),
                "Parser locations exclude inserted lines without shifting search coordinates");
            var malformed = Program.Rejected(() => V4aParser.Parse("*** Begin Patch\n*** Update File: x.txt\n@@\n?bad\n*** End Patch"));
            Program.Check(malformed.Diagnostic.Hunk == 1 && malformed.Diagnostic.ResponseLine == 4,
                "Syntax diagnostics retain their operation-local hunk and exact response line");
            var container = ContainerChecks.Fixture();
            var original = container.CatalogJson;

            var rejected = Program.Rejected(() => new PatchPlanner().Plan(container,
                "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n@@\n-missing c\n+C\n*** End Patch"));

            Program.Check(rejected.Diagnostic.Hunk == 2 && rejected.Message.Contains("does not match the original source")
                && rejected.Message.Contains("Validation stopped"), "Canonical rejection retains the new evidence and truthful coverage");
            Program.Check(container.CatalogJson == original, "Rejection-only comparisons never mutate the input container");
        }

        private static IEnumerable<string> Lines(JsonElement value, string field)
            => value.GetProperty(field).EnumerateArray().Select(line => line.GetString()!);

        private static IEnumerable<int> Numbers(JsonElement value, string field)
            => value.GetProperty(field).EnumerateArray().Select(line => line.GetInt32());

        private static PatchHunkDto Hunk(JsonElement value)
            => new(Lines(value, "search"), Lines(value, "replacement"), value.GetProperty("responseLine").GetInt32(),
                value.GetProperty("anchor").GetString(), value.GetProperty("eof").GetBoolean(), Numbers(value, "searchResponseLines"));
    }
}
