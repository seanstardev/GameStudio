using System;
using System.IO;
using System.Linq;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class ExplicitFormatTests
    {
        internal static void Run(string root)
        {
            var folder = Path.Combine(root, "explicit-agent-catalog");
            Directory.CreateDirectory(folder);
            var store = new AgentCatalogStore(folder);
            var original = store.LoadOrCreate();

            Check(original.Agents.All(agent => agent.DiffFormat == AgentDiffFormatEnum.Default)
                && AgentDiffFormats.DefaultFormat == "aider", "No shipped agent or default opts into Explicit");

            var formats = Enum.GetValues<AgentDiffFormatEnum>();

            var agents = formats.Select(format => new AgentDefinitionDto("format-" + format, format.ToString(), "favicon", "https://example.invalid/",
                "", false, "", Array.Empty<string>(), "", "", null, format));

            store.Save(new AgentCatalogDto(agents, Array.Empty<string>()));
            var restored = new AgentCatalogStore(folder).LoadOrCreate();

            Check(restored.Agents.Select(agent => agent.DiffFormat).SequenceEqual(formats), "All four distinct preferences survive XML reopening without implicit enablement");
            Check(AgentDiffFormats.Resolve(AgentDiffFormatEnum.AiderExplicit) == "aider-explicit"
                && AgentDiffFormats.Read("aider-explicit") == AgentDiffFormatEnum.AiderExplicit, "Explicit ID resolves consistently for future request snapshots");

            const string binding = "diff-explicit-discovery";
            var explicitText = PatchFormat.Syntax("aider-explicit").Replace("{{DIFF_ID}}", binding, StringComparison.Ordinal);
            var literalText = PatchFormat.Syntax("aider").Replace("{{DIFF_ID}}", binding, StringComparison.Ordinal);
            var body = PatchResponse.Normalize(PatchResponse.Marked(explicitText, binding).Single());
            var encoded = PatchParser.Parse(body).Operations[0].Hunks[0];
            var literal = PatchParser.Parse(PatchResponse.Marked(literalText, binding).Single()).Operations[0].Hunks[0];

            Check(encoded.Search.SequenceEqual(literal.Search) && encoded.Replacement.SequenceEqual(literal.Replacement),
                "Both source-owned worked examples encode exactly the same logical edit");
            Check(encoded.Search.Contains("") && encoded.Search.Any(line => line.StartsWith("    ", StringComparison.Ordinal))
                && encoded.Search.Any(line => line.StartsWith("  ", StringComparison.Ordinal) && line.StartsWith("    ", StringComparison.Ordinal) == false),
                "The real example teaches internal blank lines and multiple indentation levels together");
            Check(TextPatcher.ApplyAider(string.Join("\n", literal.Search) + "\n", encoded, "example.js", 1)
                == string.Join("\n", literal.Replacement) + "\n", "The taught Explicit example applies losslessly to the taught literal source");

            Check(InstructionExamples.Read(binding).Contains(body), "Explicit instruction example is recognized for false-response suppression");

            var marked = "GAMESTUDIO_DIFF_BEGIN:" + binding + "\n" + body + "GAMESTUDIO_DIFF_END:" + binding + "\n";
            var discovered = DiffClipboardParser.Read(marked, new[] { new DiffClipboardRequestDto(binding, "original request") }, 7);

            Check(discovered.Count == 1 && discovered[0].Generation == 7 && discovered[0].Candidates.Single() == body,
                "Generic clipboard discovery preserves Explicit body and exact listener identity without touching the OS clipboard");

            var data = Path.Combine(NativeProjectFixture.Checkout, "source", "GameStudio.Content", "Data");
            var common = File.ReadAllText(Path.Combine(data, "Agent", "Patch", "aider-common.txt"));

            foreach (var format in new[] { "aider", "aider-explicit" })
            {
                var syntax = PatchFormat.Syntax(format, path => File.ReadAllText(Path.Combine(data, path)));

                Check(syntax == PatchFormat.Syntax(format), "Live and embedded composition agree for " + format);
                Check(syntax.Contains("{{AIDER_ENCODING}}", StringComparison.Ordinal) == false
                    && syntax.Contains("first exact occurrence", StringComparison.Ordinal), "Shared Aider matching rules included once for " + format);

                var changed = PatchFormat.Syntax(format, path => path.EndsWith("aider-common.txt", StringComparison.Ordinal)
                    ? common.Replace("Never guess SEARCH text.", "Future shared rule.", StringComparison.Ordinal)
                    : File.ReadAllText(Path.Combine(data, path)));

                Check(changed.Contains("Future shared rule.", StringComparison.Ordinal), "Editing shared source reaches " + format + " automatically");
            }
        }

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
