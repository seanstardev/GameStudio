using System;
using System.Linq;
using System.Threading;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class AnchorFeedbackChecks
    {
        internal static void Run()
        {
            var source = "heading\nplanter blossoms) onto layout items; host/villageGate.js emits one local template\nnext\n";
            var partial = Failure(source, "planter blossoms) onto layout items;");

            Program.Check(partial.Message.Contains("matches only part of original source line 2")
                && partial.Message.Contains("complete physical source line")
                && partial.Message.Contains("Complete source line 2 (JSON-escaped): \"planter blossoms) onto layout items; host/villageGate.js emits one local template\"")
                && partial.Message.Contains("Do not split one source line"), "Anchor feedback explains the actual AI Studio prefix/context mistake");
            Program.Check(partial.Diagnostic.Code == "search-not-found" && partial.Diagnostic.Matches == 0
                && partial.Diagnostic.SourceLine == 2 && partial.Diagnostic.SourceEndLine == 2
                && partial.Diagnostic.ResponseLine == 3 && partial.Diagnostic.Hunk == 1,
                "Partial anchor evidence keeps exact rejection and source/body coordinates");

            var suffix = Failure("prefix needle suffix\nnext\n", "needle suffix");

            Program.Check(suffix.Message.Contains("matches only part"), "Suffix anchors receive the same proven whole-line explanation");

            var escaped = Failure("prefix \"needle\"\tend\nnext\n", "\"needle\"");

            Program.Check(escaped.Message.Contains("\\\"needle\\\"\\tend"), "Quoted source preserves visible quotes and tab escapes");

            var ambiguous = Failure("one needle\ntwo needle\nnext\n", "needle");
            var absent = Failure("unrelated\nnext\n", "missing");

            Program.Check(ambiguous.Diagnostic.SourceLine == null && ambiguous.Message.Contains("Complete source line") == false,
                "Multiple containing lines never produce a guessed correction");
            Program.Check(absent.Diagnostic.SourceLine == null && absent.Message.Contains("matches only part") == false,
                "Absent text never gets a fabricated partial-line explanation");

            var earlier = V4aAnchorFeedback.Missing(
                V4aFileUpdater.Rows("prefix needle\nnext\n", default),
                Hunk("needle"), Operation("needle"), 1, 1, default);

            Program.Check(earlier.Diagnostic.SourceLine == null, "Partial anchor hints never search before the forward cursor");

            var large = Failure("needle " + new string('x', 600) + "\nnext\n", "needle");

            Program.Check(large.Diagnostic.SourceLine == 1 && large.Message.Contains("too long to quote")
                && large.Message.Contains(new string('x', 100)) == false, "Long containing lines have coordinates without truncated correction text");

            var bounded = V4aAnchorFeedback.Missing(
                V4aFileUpdater.Rows("prefix needle\n" + new string('x', 2097152), default),
                Hunk("needle"), Operation("needle"), 0, 1, default);

            Program.Check(bounded.Diagnostic.SourceLine == null, "Incomplete character-budget searches omit even an earlier apparent match");

            var tooMany = Enumerable.Repeat(new TextRowDto("prefix needle", "\n"), 200001).ToArray();
            var rowBound = V4aAnchorFeedback.Missing(tooMany, Hunk("needle"), Operation("needle"), 0, 1, default);

            Program.Check(rowBound.Diagnostic.SourceLine == null, "Row budget bounds diagnostic-only work");

            var longAnchor = Failure("prefix " + new string('n', 513) + "\nnext\n", new string('n', 513));

            Program.Check(longAnchor.Diagnostic.SourceLine == null, "Oversized anchor evidence is omitted");

            var token = new CancellationToken(true);

            Program.Expect<OperationCanceledException>(() => V4aAnchorFeedback.Missing(
                Array.Empty<TextRowDto>(), Hunk("needle"), Operation("needle"), 0, 1, token));

            var complete = TextPatcher.ApplyV4a("prefix needle\nnext\n", Operation("prefix needle"));
            var whitespace = TextPatcher.ApplyV4a("  prefix needle  \nnext\n", Operation("prefix needle"));

            Program.Check(complete == "prefix needle\nchanged\n" && whitespace == "  prefix needle  \nchanged\n",
                "Whole-line anchors still use upstream acceptance and preserve original source text");
        }

        private static PatchRejectedException Failure(string source, string anchor)
            => Program.Rejected(() => TextPatcher.ApplyV4a(source, Operation(anchor)));

        private static PatchHunkDto Hunk(string anchor)
            => new(new[] { "next" }, new[] { "changed" }, 3, anchor);

        private static PatchOperationDto Operation(string anchor)
            => new(PatchOperationKindEnum.Update, "agents_docs/README.md", 1, 2, new[] { Hunk(anchor) });
    }
}
