using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class AiderExplicitChecks
    {
        internal static async Task RunAsync()
        {
            RoundTrips();
            Faults();
            UpstreamParity();

            await HistoryAsync();

            await RecoveryAsync(false);

            await RecoveryAsync(true);
        }

        internal static string Block(string path, string[] search, string[] replacement)
            => path + "\n<<<<<<< SEARCH\n" + JsonSerializer.Serialize(search) + "\n=======\n"
                + JsonSerializer.Serialize(replacement) + "\n>>>>>>> REPLACE\n";

        private static ParsedPatchDto Parse(string search, string replacement = "[]")
            => PatchParser.Parse(AiderExplicitSyntax.Header + "\nx.js\n<<<<<<< SEARCH\n" + search
                + "\n=======\n" + replacement + "\n>>>>>>> REPLACE\n");

        private static void RoundTrips()
        {
            var values = new[] { "  indented  ", "\ttab", "", "雪 café", "literal \\n \\u0020", "quote \" slash \\", "<<<<<<< SEARCH", "=======", ">>>>>>> REPLACE", "" };
            var hunk = Parse(JsonSerializer.Serialize(values)).Operations[0].Hunks[0];

            Program.Check(hunk.Search.SequenceEqual(values), "Explicit preserves blank lines, tabs, edges, Unicode, quotes, backslashes and marker-like source");
            Program.Check(hunk.ExplicitSearchLocations.Select(location => location.Element).SequenceEqual(Enumerable.Range(1, values.Length)),
                "Every logical element has its own identity even on one physical response line");
            Program.Check(hunk.ExplicitSearchLocations.All(location => location.ResponseLine == 4), "Minified array tokens retain actual response line 4");
            Program.Check(hunk.ExplicitSearchLocations[1].Column > hunk.ExplicitSearchLocations[0].Column, "Same-line elements retain different physical columns");

            var pretty = Parse("[\n  \"a\",\n  \"\\u0020\\t雪\",\n  \"\"\n]");
            var prettyHunk = pretty.Operations[0].Hunks[0];

            Program.Check(prettyHunk.Search.SequenceEqual(new[] { "a", " \t雪", "" }), "Pretty arrays decode explicit space/tab escapes losslessly");
            Program.Check(prettyHunk.ExplicitSearchLocations[1].ResponseLine == 6 && prettyHunk.ExplicitSearchLocations[1].Column == 3,
                "Pretty element has original physical line and UTF-16 column");
            Program.Check(Parse("[\"é\",\"雪\",\"z\"]").Operations[0].Hunks[0].ExplicitSearchLocations[2].Column == 10,
                "UTF-8 byte offsets map to source character columns after non-ASCII tokens");

            var crlf = PatchParser.Parse((AiderExplicitSyntax.Header + "\n" + Block("x.js", new[] { "b" }, new[] { "B" })).Replace("\n", "\r\n"));
            Program.Check(crlf.Format == PatchFormatEnum.AiderExplicit && crlf.Operations[0].Hunks[0].Search[0] == "b", "CRLF transport preserves decoded values and format");

            var empty = Parse("[]", "[\"\"]").Operations[0].Hunks[0];
            Program.Check(TextPatcher.ApplyAider("x", empty, "x.js", 1) == "x\n", "Empty array appends one blank line without an invented separator");
            var ending = Parse("[]", "[\"x\",\"\"]").Operations[0].Hunks[0];
            Program.Check(TextPatcher.ApplyAider("", ending, "x.js", 1) == "x\n\n", "Terminal blank elements are actual extra source newlines");
            var marker = Parse("[]", "[\"x.js\",\"```\",\"<<<<<<< SEARCH\",\"```\"]").Operations[0].Hunks[0];
            Program.Check(TextPatcher.ApplyAider("", marker, "x.js", 1) == "x.js\n```\n<<<<<<< SEARCH\n```\n", "Decoded source never re-enters filename/fence/marker parsing");

            var body = AiderExplicitSyntax.Header + "\n" + Block("x.js", new[] { "b" }, new[] { "B" });
            var framed = "````text\nGAMESTUDIO_DIFF_BEGIN:binding\n" + body + "GAMESTUDIO_DIFF_SUMMARY: First label.\nGAMESTUDIO_DIFF_END:binding\n````\n";
            var extracted = PatchResponse.Marked(framed, "binding").Single();

            Program.Check(PatchParser.Parse(extracted).Summary == "First label.", "Normal framing and optional summary reach Explicit parser");
            Program.Check(PatchResponse.WithoutSummary(extracted) == PatchResponse.WithoutSummary(extracted.Replace("First label.", "Other label.")), "Summary never changes Explicit edit identity");
            Program.Check(PatchResponse.Marked(framed, "other").Count == 0, "Explicit has no routing bypass");

            var baseline = ContainerChecks.Fixture();
            var planner = new PatchPlanner();
            var sequential = planner.Plan(baseline, body + Block("x.js", new[] { "B" }, new[] { "C" }) + Block("new.txt", Array.Empty<string>(), new[] { "created" }));

            Program.Check(sequential.Container.Resources.Single(resource => resource.Path == "x.js").Text == "a\nC\nc\n", "Explicit blocks share evolving-document matching");
            Program.Check(sequential.Container.Resources.Single(resource => resource.Path == "new.txt").Text == "created\n", "Explicit empty SEARCH creates safe new document");
            Program.Check(baseline.Resources.Single(resource => resource.Path == "x.js").Text == "a\nb\nc\n", "Planning is immutable");
            Program.Rejected(() => planner.Plan(baseline, body + Block("x.js", new[] { "missing" }, new[] { "bad" })));
            Program.Check(baseline.Resources.Single(resource => resource.Path == "x.js").Text == "a\nb\nc\n", "Later failure leaves entire original unchanged");

            foreach (var path in new[] { "../x.js", "game.html", "host/bridge.js", "state/applied/a.xml", "storage/x.json" })
                Program.Rejected(() => planner.Plan(baseline, AiderExplicitSyntax.Header + "\n" + Block(path, Array.Empty<string>(), new[] { "bad" })));

            Program.Check(new PatchHunkDto(Array.Empty<string>(), Array.Empty<string>(), 1, null, false, null, null).ContextLines.Count == 0,
                "Existing explicit-null context constructor remains unambiguous");

            Program.Expect<ArgumentOutOfRangeException>(() => new PatchLineLocationDto(0, 1, 1, "x"));
            Program.Expect<ArgumentNullException>(() => new PatchLineLocationDto(1, 1, 1, null!));
            Program.Expect<ArgumentException>(() => new PatchHunkDto(Array.Empty<string>(), Array.Empty<string>(), 1, null, false, null, null,
                explicitSearchLocations: Array.Empty<PatchLineLocationDto>()));
            Program.Expect<ArgumentOutOfRangeException>(() => new PatchDiagnosticDto("test", element: 0));
            Program.Expect<ArgumentException>(() => new PatchDiagnosticDto("test", section: "unknown"));

            Program.Expect<ArgumentNullException>(() => AiderExplicitParser.Parse(null!));
            Program.Expect<ArgumentNullException>(() => AiderExplicitSyntax.LooksLike(null!));
        }

        private static void Faults()
        {
            foreach (var invalid in new[] { "null", "{}", "[null]", "[1]", "[[]]", "[\"a\",]", "[\"a\"", "[\"bad\\q\"]", "[\"a\\nb\"]", "[\"a\\rb\"]", "[\"a\\u2028b\"]", "[] []", "[\"\\uD800\"]" })
            {
                var error = Program.Rejected(() => Parse(invalid));

                Program.Check(error.Diagnostic.Code == "invalid-encoding" && error.Diagnostic.Path == "x.js" && error.Diagnostic.Block == 1,
                    "Malformed Explicit rejects atomically with block/path: " + invalid);
                Program.Check(error.Diagnostic.Section == "SEARCH" && error.Diagnostic.Element >= 1
                    && error.Diagnostic.ResponseLine >= 4 && error.Diagnostic.Column >= 1 && error.Message.Contains("encoded input"),
                    "Encoding failure quotes original input and physical coordinates: " + invalid);
            }

            var unicode = Program.Rejected(() => Parse("[\"\uD800\"]"));
            Program.Check(unicode.Diagnostic.Section == "SEARCH" && unicode.Diagnostic.Element == null
                && unicode.Diagnostic.ResponseLine == 4 && unicode.Diagnostic.Column == 3,
                "Invalid raw UTF-16 rejects without source substitution or an invented element number");

            var unsafePath = Program.Rejected(() => PatchParser.Parse(AiderExplicitSyntax.Header + "\n"
                + Block("../unsafe.js", Array.Empty<string>(), new[] { "bad" })));

            Program.Check(unsafePath.Diagnostic.Block == 1 && unsafePath.Diagnostic.ResponseLine == 2 && unsafePath.Diagnostic.Column == 1,
                "Forbidden-path faults retain their original block and path-line coordinates");
            Program.Check(Program.Rejected(() => Parse("[\"bad\\q\"]")).Message.Contains("BytePositionInLine", StringComparison.Ordinal) == false,
                "Encoding errors do not mix JSON-local positions with mapped response coordinates");

            var replacement = Program.Rejected(() => Parse("[]", "[\"a\",2]"));
            Program.Check(replacement.Diagnostic.Section == "REPLACE" && replacement.Diagnostic.Element == 2
                && replacement.Diagnostic.ResponseLine == 6 && replacement.Diagnostic.Column == 6, "Replacement token error identifies exact element, line and column");

            var hunk = Parse("[\"absent\", \"second\"]", "[\"new\"]").Operations[0].Hunks[0];
            var mismatch = Program.Rejected(() => TextPatcher.ApplyAider("unrelated\n", hunk, "x.js", 2));

            Program.Check(mismatch.Diagnostic.Block == 2 && mismatch.Diagnostic.Section == "SEARCH" && mismatch.Diagnostic.Element == 1
                && mismatch.Diagnostic.ResponseLine == 4 && mismatch.Diagnostic.Column == 2 && mismatch.Diagnostic.SourceLine == null,
                "Unmatched sequence reports real SEARCH start without fabricating a source coordinate");
            Program.Check(mismatch.Message.Contains("\"absent\"") && mismatch.Message.Contains("starts the unmatched block"), "Match fault quotes actual encoded element without alleging that line alone failed");
            Program.Rejected(() => PatchParser.Parse(AiderExplicitSyntax.Header + "\nx.js\n<<<<<<< SEARCH\n[]\n=======\n[]"));
            Program.Rejected(() => PatchParser.Parse("GAMESTUDIO_PATCH_FORMAT:unknown\nx.js\n<<<<<<< SEARCH\n[]\n=======\n[]\n>>>>>>> REPLACE\n"));
        }

        private static void UpstreamParity()
        {
            using var fixture = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "aider-upstream-vectors.json")));
            foreach (var item in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                if (item.GetProperty("mode").GetString() != "apply")
                    continue;

                // Literal wrapper cleanup is deliberately inapplicable to quoted source.
                if (item.GetProperty("id").GetString() is "wrapped-search" or "wrapped-replacement")
                    continue;

                var literal = AiderParser.Parse(item.GetProperty("body").GetString()!);

                var body = AiderExplicitSyntax.Header + "\n" + string.Concat(literal.Operations.Select(operation => Block(operation.Path,
                    LiteralLines(operation.Hunks[0].Search), LiteralLines(operation.Hunks[0].Replacement))));

                var parsed = PatchParser.Parse(body);
                var result = item.GetProperty("source").GetString()!;
                PatchRejectedException? failure = null;

                try
                {
                    foreach (var operation in parsed.Operations)
                        result = TextPatcher.ApplyAider(result, operation.Hunks[0], operation.Path, operation.Number);
                }
                catch (PatchRejectedException error)
                {
                    failure = error;
                }

                var id = item.GetProperty("id").GetString();
                Program.Check((failure == null) == item.GetProperty("accepted").GetBoolean(), "Explicit shares upstream matching verdict: " + id);
                if (failure == null)
                    Program.Check(result == item.GetProperty("result").GetString(), "Explicit shares upstream output: " + id);
            }
        }

        private static string[] LiteralLines(System.Collections.Generic.IReadOnlyList<string> lines)
        {
            // Ordinary Aider's presentation cleanup consumes one terminal empty row.
            // Explicit elements already express source lines, so encode the effective literal payload.
            return lines.Count > 0 && lines[lines.Count - 1] == ""
                ? lines.Take(lines.Count - 1).ToArray()
                : lines.ToArray();
        }

        private static async Task RecoveryAsync(bool afterWrite)
        {
            var storage = new MemoryProjectStorage();
            var original = ContainerCodec.Write(ContainerChecks.Fixture());
            storage.Seed("game.html", original);
            storage.FailGameWrite = 1;
            storage.FailAfterWrite = afterWrite;
            using var session = await ProjectSession.OpenAsync(storage);
            var body = AiderExplicitSyntax.Header + "\n" + Block("x.js", new[] { "b" }, new[] { "B" });

            try
            {
                await session.ApplyAsync("diff-explicit-recovery", body);

                throw new InvalidOperationException(
                    "Expected an interrupted game write.");
            }
            catch (ProjectMutationException error)
            {
                Program.Check(error.Result.Outcome == MutationOutcomeEnum.RecoveryRequired, "Explicit interrupted commit retains durable recovery intent");
            }

            await session.CloseAsync();
            using var reopened = await ProjectSession.OpenAsync(storage);
            var detail = await reopened.ReadHistoryDetailAsync("diff-explicit-recovery.xml");

            Program.Check(detail?.Entry.SourceFormat == "aider-explicit", "Recovery preserves Explicit format attribution");

            await reopened.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { "diff-explicit-recovery.xml" });
            Program.Check(storage.Text("game.html") == original, "Recovered Explicit commit undoes exactly");
        }

        private static async Task HistoryAsync()
        {
            var storage = new MemoryProjectStorage();
            var original = ContainerCodec.Write(ContainerChecks.Fixture());
            storage.Seed("game.html", original);
            var body = AiderExplicitSyntax.Header + "\n" + Block("x.js", new[] { "b" }, new[] { "B" });
            using var session = await ProjectSession.OpenAsync(storage);

            await session.ApplyAsync("diff-explicit-one", body);
            var changed = storage.Text("game.html");
            var detail = await session.ReadHistoryDetailAsync("diff-explicit-one.xml");

            Program.Check(detail?.Entry.SourceFormat == "aider-explicit", "History persists the real Explicit format");

            await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { "diff-explicit-one.xml" });
            Program.Check(storage.Text("game.html") == original, "Explicit Undo restores byte-identical base");

            await session.CloseAsync();
            using var reopened = await ProjectSession.OpenAsync(storage);

            await reopened.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { "diff-explicit-one.xml" });
            Program.Check(storage.Text("game.html") == changed, "Explicit Redo survives reopening and restores exact changed bytes");

            var duplicate = await reopened.ApplyAsync("diff-explicit-one", body);
            Program.Check(duplicate.Outcome == MutationOutcomeEnum.AlreadyReceived, "Explicit keeps existing receipt/replay safeguards");
        }
    }
}
