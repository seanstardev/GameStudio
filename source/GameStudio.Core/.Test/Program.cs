using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using GameStudio.Core.Response;

namespace GameStudio.Core.Tests
{
    /// <summary>Checks the portable response formats and their public input boundaries.</summary>
    internal static class Program
    {
        public static void Main()
        {
            ResourceChecks.Run();

            Expect<ArgumentNullException>(() => AiderSyntax.IsSearch(null!));
            Expect<ArgumentNullException>(() => AiderSyntax.IsDivider(null!));
            Expect<ArgumentNullException>(() => AiderSyntax.IsReplace(null!));
            Check(AiderSyntax.IsSearch("\x1f<<<<< SEARCH>\x1f") && AiderSyntax.IsReplace("  >>>>>>>>> REPLACE  "),
                "Aider delimiter grammar follows upstream marker widths and whitespace");

            var body = "source/player.js\n<<<<<<< SEARCH\n  old();\n=======\n  next();\n>>>>>>> REPLACE\n";
            var complete = Wrap("game-agent", body);

            Check(PatchResponse.Marked(complete, "game-agent").Single() == body, "Complete markers preserve exact code and indentation");
            Check(PatchResponse.Marked(complete, "other-agent").Count == 0, "Another binding cannot capture the response");
            Check(PatchResponse.Marked("GAMESTUDIO_DIFF_BEGIN\n" + body + "GAMESTUDIO_DIFF_END\n", "game-agent").Count == 0,
                "Bare bookends without the full UID cannot be routed or silently repaired");
            Check(PatchResponse.Marked(complete, "game").Count == 0, "Binding prefixes cannot capture a response");
            Check(PatchResponse.Marked(complete.Replace("GAMESTUDIO_DIFF_END:", "missing:"), "game-agent").Count == 0,
                "An absent closing marker remains incomplete");
            Check(PatchResponse.Marked(complete.Replace("GAMESTUDIO_DIFF_END:", "+GAMESTUDIO_DIFF_END:"), "game-agent").Count == 0,
                "A prefixed closing marker is not silently repaired");
            Check(PatchResponse.Marked(Wrap("game.agent+1", body), "game.agent+1").Single() == body,
                "Binding punctuation is literal rather than a pattern");
            Check(PatchResponse.Marked(Wrap("gameXagenttt1", body), "game.agent+1").Count == 0,
                "Pattern-like binding punctuation cannot match another binding");
            Check(PatchResponse.Marked(complete.Replace("\n", "\r\n"), "game-agent").Single() == body.Replace("\n", "\r\n"),
                "CRLF response bodies are preserved until explicit normalization");
            Check(PatchResponse.Marked(Wrap("game-agent", " \n\t\n"), "game-agent").Count == 0, "Whitespace-only bodies are ignored");
            Check(PatchResponse.Marked(complete + complete, "game-agent").Count == 1, "Repeated identical bodies are deduplicated");

            var candidates = PatchResponse.Marked(string.Concat(Enumerable.Range(0, 20).Select(index => Wrap("game-agent", "body-" + index + "\n"))), "game-agent");

            Check(candidates.Count == 17, "The overflow sentinel remains bounded at seventeen distinct bodies");
            Check(candidates.SequenceEqual(Enumerable.Range(0, 17).Select(index => "body-" + index + "\n")), "Candidate order is preserved");
            Expect<NotSupportedException>(() => ((IList<string>)candidates).Add("mutation"));
            Check(PatchResponse.Normalize("\uFEFF\uFEFF  line\r\n\tsecond\rthird") == "  line\n\tsecond\rthird",
                "Normalization preserves indentation, lone CR and content");
            var numberedBody = "*** Begin Patch\n\n*** Update File: x.js\n\n@@\n-old\nnot-prefixed\n*** End Patch\n";
            var numberedEnvelope = "```text\n" + Wrap("game-agent", numberedBody) + "```\n";
            var extractedBody = PatchResponse.Normalize(PatchResponse.Marked(numberedEnvelope.Replace("\n", "\r\n"), "game-agent").Single());
            Check(extractedBody == numberedBody && extractedBody.Split('\n')[6] == "not-prefixed",
                "Outer fence, UID markers and CRLF normalization leave offending response body line 7 unchanged");
            Expect<ArgumentNullException>(() => PatchResponse.Marked(null!, "binding"));
            Expect<ArgumentNullException>(() => PatchResponse.Marked("text", null!));
            Expect<ArgumentException>(() => PatchResponse.Marked("text", " \t"));
            Expect<ArgumentNullException>(() => PatchResponse.Normalize(null!));
            Expect<ArgumentNullException>(() => PatchResponse.WithoutSummary(null!));
            var annotated = body + "GAMESTUDIO_DIFF_SUMMARY: Move grass and seaweed.\n";
            Check(PatchResponse.WithoutSummary(annotated).TrimEnd('\n') == body.TrimEnd('\n'),
                "Optional history text is excluded from edit identity");
            Check(PatchResponse.Marked(Wrap("game-agent", annotated), "game-agent").Single() == annotated,
                "Summary metadata reaches canonical validation intact");
            Check(PatchResponse.WithoutSummary(annotated.Replace("\n", "\r\n")).TrimEnd('\n') == body.TrimEnd('\n'),
                "Summary-independent identity also normalizes CRLF transport");
            var literal = body.Replace("  next();", "GAMESTUDIO_DIFF_SUMMARY: literal source");
            Check(PatchResponse.WithoutSummary(literal) == literal, "Summary-like source lines inside replacements remain literal");
            Check(PatchResponse.WithoutSummary(body) == body, "Responses without metadata remain unchanged");
            var v4a = "*** Begin Patch\n*** Update File: source/player.js\n@@\n-old();\n+next();\n*** End Patch\n";
            Check(PatchResponse.WithoutSummary(v4a + "GAMESTUDIO_DIFF_SUMMARY: Update player.\n").TrimEnd('\n') == v4a.TrimEnd('\n'),
                "V4A metadata is excluded from the same native replay identity");
            Check(PatchResponse.Marked(Wrap("game-agent", v4a), "game-agent").Single() == v4a,
                "The same native routing contract accepts a complete V4A body");
            Check(PatchFormat.Default == "v4a", "V4A is the default outgoing format");
            foreach (var format in new[] { "v4a", "aider", "aider-explicit" })
            {
                var composed = PatchFormat.Compose("{{PATCH_FORMAT}}\n{{PATCH_SYNTAX}}\n{{TASK}}", format);
                Check(composed.StartsWith(PatchFormat.Name(format), StringComparison.Ordinal) && composed.Contains("{{TASK}}"),
                    "Shared composition selects " + format + " without consuming request placeholders");

                var inactiveMarker = format == "v4a"
                    ? "<<<<<<< SEARCH"
                    : "*** Begin Patch";

                Check(composed.Contains(inactiveMarker) == false,
                    "The " + format + " attachment does not expose the inactive syntax");
            }

            Expect<ArgumentNullException>(() => PatchFormat.Syntax("aider", null!));

            var examples = InstructionExamples.Read("game-agent");
            Check(examples.Any(value => value.Contains("*** Update File: example.js", StringComparison.Ordinal))
                && examples.Any(value => value.StartsWith("example.js\n<<<<<<< SEARCH", StringComparison.Ordinal)),
                "Maintained V4A and Aider examples both provide minimal edit bodies");
            Check(examples.Count == 3 && examples.All(value => value.Length < 2048),
                "The three complete maintained examples are recognized without comparing the broad instruction blob");

            var supplied = "## Task\n" + Wrap("game-agent", "Do not suppress this user-supplied patch\n")
                + "\n## Format example\n" + Wrap("game-agent", "Current custom example\n") + "\n## Delivery\nOther prose";

            var currentExamples = InstructionExamples.Read("game-agent", supplied);
            Check(currentExamples.Contains("Current custom example\n")
                && currentExamples.Any(value => value.Contains("Do not suppress", StringComparison.Ordinal)) == false,
                "Only designated example sections are learned, not patches quoted in the task");

            var duplicatedHeading = "## Task\n## Format example\n" + Wrap("game-agent", "Task quotation\n")
                + "\n## Start here\n" + supplied;

            Check(InstructionExamples.Read("game-agent", duplicatedHeading).Contains("Task quotation\n") == false,
                "A task quoting an example heading cannot replace the maintained example section");
            Check(InstructionExamples.Read("different-pair", supplied).Contains("Current custom example\n") == false,
                "A supplied instruction example with another binding cannot be learned for this pair");

            var revised = supplied.Replace("## Format example", "## Complete format example");
            var legacy = "## Required bookends — copy these exact lines\n" + Wrap("game-agent", "Legacy bookend quote\n");

            Check(InstructionExamples.Read("game-agent", revised).Contains("Current custom example\n"),
                "The revised complete-example heading recognizes supplied current instructions");

            var quotedLegacy = "## Task\n## Format example\n" + Wrap("game-agent", "Old heading in task\n")
                + "## Required bookends — copy these exact lines\n" + Wrap("game-agent", "Old bookends in task\n")
                + revised;

            Check(InstructionExamples.Read("game-agent", quotedLegacy).Any(value => value.Contains("in task", StringComparison.Ordinal)) == false,
                "A current instruction file cannot learn legacy example headings quoted in its task");
            Check(InstructionExamples.Read("game-agent", legacy).Contains("Legacy bookend quote\n"),
                "Older supplied bookend instructions remain recognized");
            Check(PatchResponse.Marked("[Download](https://example.invalid/patch)\n````text\n" + Wrap("game-agent", v4a) + "````\n", "game-agent").Single() == v4a,
                "A download before the fenced patch never shifts extracted response coordinates");
            Expect<ArgumentNullException>(() => InstructionExamples.Read(null!));

            var assembly = typeof(PatchResponse).Assembly;
            var framework = (TargetFrameworkAttribute)assembly.GetCustomAttributes(typeof(TargetFrameworkAttribute), false).Single();

            Check(framework.FrameworkName == ".NETStandard,Version=v2.0", "The actual library targets .NET Standard 2.0");
            Check(assembly.GetReferencedAssemblies().All(reference => reference.Name == "netstandard"),
                "The library has no Avalonia, WebView2 or host dependency");
            Console.WriteLine("PASS Portable response extraction and public input boundaries.");
        }

        private static string Wrap(string id, string body)
            => "GAMESTUDIO_DIFF_BEGIN:" + id + "\n" + body + "GAMESTUDIO_DIFF_END:" + id + "\n";

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }

        private static void Expect<T>(Action action) where T : Exception
        {
            try
            {
                action();
            }
            catch (T)
            {
                Console.WriteLine("PASS Rejects " + typeof(T).Name);

                return;
            }

            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }
    }
}
