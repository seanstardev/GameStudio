using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class AiderUpstreamChecks
    {
        internal static void Run()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "aider-upstream-vectors.json");
            using var fixture = JsonDocument.Parse(File.ReadAllBytes(path));
            Program.Check(fixture.RootElement.GetProperty("upstream").GetString() == "5dc9490bb35f9729ef2c95d00a19ccd30c26339c",
                "Aider reference vectors pin their upstream revision");

            foreach (var item in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                string? actual = null;
                PatchRejectedException? failure = null;

                try
                {
                    var parsed = AiderParser.Parse(item.GetProperty("body").GetString()!);
                    if (item.GetProperty("mode").GetString() == "parse")
                    {
                        actual = string.Join("|", parsed.Operations.Select(operation => operation.Path));
                    }
                    else
                    {
                        actual = item.GetProperty("source").GetString()!;
                        foreach (var operation in parsed.Operations)
                            actual = TextPatcher.ApplyAider(actual, operation.Hunks[0], operation.Path, operation.Number);
                    }
                }
                catch (PatchRejectedException error)
                {
                    failure = error;
                }
                var label = item.GetProperty("id").GetString() + ": " + item.GetProperty("reason").GetString();
                var accepted = item.GetProperty("accepted").GetBoolean();
                Program.Check((failure == null) == accepted, "Aider reference verdict " + label + " " + failure?.Message);
                if (accepted)
                    Program.Check(actual == item.GetProperty("result").GetString(), "Aider reference exact output " + label);
            }

            Program.Expect<ArgumentException>(() => TextPatcher.ApplyAider("a\n", new PatchHunkDto(new[] { "a" }, new[] { "A" }, 1), "", 1));
            Program.Check(TextPatcher.ApplyAider("a\nc\n", new PatchHunkDto(new[] { "a", "...", "c" }, new[] { "..." }, 1), "x.js", 1) == "",
                "A valid empty ellipsis result survives upstream's truthiness bug too");

            PlannerChecks();
            FramingChecks();
        }

        private static void PlannerChecks()
        {
            var baseline = ContainerChecks.Fixture();
            var original = baseline.CatalogJson;
            var planner = new PatchPlanner();
            var body = Block("x.js", "a\nb\nc\n", "");
            var cleared = planner.Plan(baseline, body);
            var empty = cleared.Container.Resources.Single(resource => resource.Path == "x.js");
            Program.Check(empty.Text == "" && empty.Uid == baseline.Resources.Single(resource => resource.Path == "x.js").Uid,
                "Aider all-content removal retains an empty document with its original identity");
            Program.Check(cleared.Operations.Single().Operation == "modify", "Empty result is not a document deletion");
            Program.Check(baseline.CatalogJson == original, "Aider plan does not mutate its input");

            var wrapped = planner.Plan(baseline, "x.js\n```not-a-current-file.js\n<<<<<<< SEARCH\nb\n=======\nB\n>>>>>>> REPLACE\n```");
            Program.Check(wrapped.Container.Resources.Single(resource => resource.Path == "x.js").Text == "a\nB\nc\n",
                "Upstream filename wrappers prefer an explicit exact current path without fuzzy retargeting");
            Program.Check(wrapped.Operations.Single().Path == "x.js", "The selected wrapper path remains explicit and exact");

            var appended = planner.Plan(baseline, Block("x.js", "", "d\n"));
            Program.Check(appended.Container.Resources.Single(resource => resource.Path == "x.js").Text == "a\nb\nc\nd\n",
                "Empty SEARCH appends in the authoritative planner");

            var created = planner.Plan(baseline, Block("new.txt", " \n", "text\n"));
            Program.Check(created.Container.Resources.Single(resource => resource.Path == "new.txt").Text == "text\n",
                "Whitespace-only SEARCH can create a missing safe document");

            var sequential = planner.Plan(baseline, Block("x.js", "b\n", "B\n") + Block("x.js", "B\n", "C\n"));
            Program.Check(sequential.Container.Resources.Single(resource => resource.Path == "x.js").Text == "a\nC\nc\n",
                "Later blocks match the evolving named document");

            var failed = Program.Rejected(() => planner.Plan(baseline,
                Block("x.js", "b\n", "B\n") + Block("host/main.js", "b\n", "C\n")));

            Program.Check(failed.Diagnostic.Path == "host/main.js" && failed.Diagnostic.Block == 2,
                "Aider never retargets a failed named block to another matching file");
            Program.Check(baseline.CatalogJson == original, "A later block failure preserves atomicity");
            Program.Check(failed.Message.Contains("Validation stopped") && failed.Message.Contains("uniform-indentation"),
                "Aider fault names the actual matching passes and qualifies first-error coverage");

            foreach (var target in new[] { "../x.js", "/x.js", "game.html", "host/bridge.js", "storage/a.json" })
                Program.Rejected(() => planner.Plan(baseline, Block(target, "", "bad\n")));

            var missing = Program.Rejected(() => planner.Plan(baseline, Block("X.js", "a\n", "A\n")));
            Program.Check(missing.Diagnostic.Code == "path-conflict", "Filename case is not guessed");

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            Program.Expect<OperationCanceledException>(() => planner.Plan(baseline, body, cancellation.Token));
        }

        private static void FramingChecks()
        {
            for (var count = 5; count <= 9; count++)
            {
                var marker = new string('>', count) + " REPLACE ";
                var body = Block("x.js", "b\n", "B\n").Replace(">>>>>>> REPLACE", marker);
                var withSummary = body + "GAMESTUDIO_DIFF_SUMMARY: Change b.\n";
                Program.Check(AiderParser.Parse(withSummary).Summary == "Change b.", "Aider variant terminator retains summary");
                Program.Check(PatchResponse.WithoutSummary(withSummary) == body + "\n",
                    "Aider variant summary is excluded from duplicate identity");
            }
            var divider = Block("x.js", "b\n", "B\n").Replace(">>>>>>> REPLACE", "=======");
            Program.Check(AiderParser.Parse(divider + "GAMESTUDIO_DIFF_SUMMARY: Change b.\n").Summary == "Change b.",
                "Upstream divider terminator shares the same summary rule");

            var incomplete = Program.Rejected(() => AiderParser.Parse("prose\nx.js\n<<<<<<< SEARCH\nb\n=======\nB\n"));
            Program.Check(incomplete.Diagnostic.Block == 1 && incomplete.Diagnostic.ResponseLine == 3,
                "A truncated block reports its real opening including preceding prose");

            var unicode = Program.Rejected(() => AiderParser.Parse("prose\u2028x.js\n<<<<<<< SEARCH\nb\n=======\nB\n"));
            Program.Check(unicode.Diagnostic.ResponseLine == 2,
                "Unicode splitlines support does not invent extra LF-based response-body coordinates");

            var literal = Block("x.js", "b\n", "GAMESTUDIO_DIFF_SUMMARY: literal\n");
            Program.Check(PatchResponse.WithoutSummary(literal) == literal, "Literal replacement summaries are never stripped");
        }

        private static string Block(string path, string search, string replacement)
            => path + "\n<<<<<<< SEARCH\n" + search + "=======\n" + replacement + ">>>>>>> REPLACE\n";
    }
}
