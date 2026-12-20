using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class V4aCompatibilityChecks
    {
        internal static void Run()
        {
            using var fixtures = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
                "Fixtures", "v4a-upstream-compatibility.json")));

            var count = 0;
            foreach (var item in fixtures.RootElement.EnumerateArray())
            {
                count++;
                var id = item.GetProperty("id").GetString()!;
                var body = Body(item);
                var mode = item.GetProperty("mode").GetString();
                var accepted = item.GetProperty("accepted").GetBoolean();
                var container = ContainerChecks.Fixture();
                var original = container.CatalogJson;
                string? result = null;
                PatchRejectedException? rejection = null;

                try
                {
                    if (mode == "plan")
                    {
                        new PatchPlanner().Plan(container, body);
                    }
                    else
                    {
                        var parsed = PatchParser.Parse(body);

                        result = mode == "parse"
                            ? "Parsed " + parsed.Operations.Count + " operations"
                            : TextPatcher.ApplyV4a(item.GetProperty("source").GetString()!, parsed.Operations[0]);
                    }
                }
                catch (PatchRejectedException error)
                {
                    rejection = error;
                }
                Program.Check(accepted == (rejection == null), "Upstream compatibility verdict: " + id);
                if (accepted)
                    Program.Check(result == item.GetProperty("result").GetString(), "Upstream compatibility output: " + id);
                else if (item.TryGetProperty("code", out var code))
                    Program.Check(rejection!.Diagnostic.Code == code.GetString(), "Retained Studio safeguard: " + id);

                Program.Check(container.CatalogJson == original, "Planning never writes its source container: " + id);
            }
            Program.Check(count == 47, "Every case in the approved upstream audit is replayed");
            MetadataAndCoordinates();
        }

        private static void MetadataAndCoordinates()
        {
            const string patch = "\n  *** Begin Patch  \n*** Environment ID: different-host\n*** Update File: x.txt\n-old\n+new\n*** End Patch\n";
            var parsed = PatchParser.Parse(patch);

            Program.Check(parsed.EnvironmentId == "different-host", "Compatibility environment is retained as metadata only");
            Program.Check(parsed.Operations[0].ResponseLine == 4 && parsed.Operations[0].Hunks[0].ResponseLine == 5,
                "Outer padding and environment preamble retain original response coordinates");
            var marked = "GAMESTUDIO_DIFF_BEGIN:game-agent\n" + patch + "GAMESTUDIO_DIFF_END:game-agent\n";

            Program.Check(PatchResponse.Marked(marked, "game-agent").Single() == patch,
                "The actual outer binding still selects an environment-bearing response");
            Program.Check(PatchResponse.Marked(marked, "different-host").Count == 0,
                "Environment metadata cannot retarget a response to another listener");
            foreach (var preamble in new[] { "*** Environment ID:\n", "*** Environment ID: one\n*** Environment ID: two\n" })
                Program.Rejected(() => V4aParser.Parse("*** Begin Patch\n" + preamble + "*** Add File: x.txt\n+new\n*** End Patch\n"));

            const string literal = "*** Begin Patch\n*** Update File: x.txt\n@@\n *** Update File: literal.txt\n-old\n+new\n*** End Patch\n";
            var update = V4aParser.Parse(literal).Operations.Single();

            Program.Check(TextPatcher.ApplyV4a("*** Update File: literal.txt\nold\n", update)
                == "*** Update File: literal.txt\nnew\n", "Indented structural-looking text remains literal context");
            var malformed = Program.Rejected(() => V4aParser.Parse("\n*** Begin Patch\n*** Add File: x.txt\nbad\n*** End Patch\n"));

            Program.Check(malformed.Diagnostic.ResponseLine == 4, "Malformed content coordinates count leading transport blanks");
            var catalog = JsonNode.Parse(ContainerChecks.Fixture().CatalogJson)!;
            var sourceEntry = catalog["entries"]!.AsArray().Single(entry => entry!["path"]!.GetValue<string>() == "x.js")!;
            sourceEntry["lines"] = new JsonArray("a\rb\rc\r");
            var container = ContainerCodec.ReadCatalog(catalog.ToJsonString());

            var plan = new PatchPlanner().Plan(container,
                "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n");

            Program.Check(plan.Container.Resources.Single(resource => resource.Path == "x.js").Text == "a\rB\rc\r",
                "Bare-CR matching survives trusted container planning, module validation and canonical serialization");

            var raw = "*** Begin Patch\n*** Add File: x.txt\n+new\n*** End Patch  \n";

            Program.Check(PatchResponse.WithoutSummary(raw + "GAMESTUDIO_DIFF_SUMMARY: New file.\n") == raw + "\n",
                "Padded final markers do not put history summaries into edit identity");
        }

        private static string Body(JsonElement item)
        {
            if (item.TryGetProperty("generate", out var recipe) == false)
                return item.GetProperty("body").GetString()!;

            return recipe.GetString() switch
            {
                "input-size-limit" => "*** Begin Patch\n*** Add File: x.txt\n+" + new string('x', 2097152) + "\n*** End Patch\n",
                "hunk-count-limit" => "*** Begin Patch\n*** Update File: x.txt\n" + string.Concat(Enumerable.Repeat("@@\n+new\n", 4097)) + "*** End Patch\n",
                "operation-count-limit" => "*** Begin Patch\n" + string.Concat(Enumerable.Range(0, 4097).Select(index => "*** Add File: f" + index + ".txt\n")) + "*** End Patch\n",
                _ => throw new InvalidDataException(
                    "Unknown compatibility fixture recipe.")
            };
        }
    }
}
