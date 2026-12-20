using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GameStudio.Core.Response
{
    /// <summary>Identifies examples supplied with a request so an echoed example can be distinguished from a proposed edit.</summary>
    public static class InstructionExamples
    {
        /// <summary>Diagnostic exclusion only: preserves nonempty lines exactly, ignoring rendered blank-line changes.</summary>
        public static string ComparisonText(string text)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));

            return string.Join("\n", PatchResponse.WithoutSummary(text).Split('\n').Where(line => line.Length > 0));
        }

        public static IReadOnlyList<string> Read(string id, string? suppliedInstructions = null)
        {
            if (id == null)
                throw new ArgumentNullException(nameof(id));
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException(
                    "A game-agent binding ID is required.", nameof(id));

            using var stream = typeof(InstructionExamples).Assembly.GetManifestResourceStream("GameStudio.Core.Instructions.template.txt")
                ?? throw new InvalidOperationException(
                    "The common instruction template is unavailable.");

            using var reader = new StreamReader(stream);
            var template = reader.ReadToEnd();
            var documents = new List<string>();
            foreach (var format in new[] { "v4a", "aider", "aider-explicit" })
                documents.Add(PatchFormat.Compose(template, format).Replace("{{DIFF_ID}}", id));
            if (suppliedInstructions != null)
                documents.Add(suppliedInstructions);

            var examples = new List<string>();
            foreach (var document in documents)
            {
                var normalized = PatchResponse.Normalize(document);
                var completeStart = normalized.LastIndexOf("## Complete format example\n", StringComparison.Ordinal);
                var legacyStart = normalized.LastIndexOf("## Format example\n", StringComparison.Ordinal);
                var headers = new List<string>();

                if (completeStart > legacyStart)
                    headers.Add("## Complete format example");
                else
                {
                    headers.Add("## Required bookends — copy these exact lines");
                    headers.Add("## Format example");
                }

                foreach (var header in headers)
                {
                    var start = normalized.LastIndexOf(header + "\n", StringComparison.Ordinal);
                    if (start < 0)
                        continue;

                    var end = normalized.IndexOf("\n## ", start + header.Length, StringComparison.Ordinal);

                    var section = end < 0
                        ? normalized.Substring(start)
                        : normalized.Substring(start, end - start);

                    examples.AddRange(PatchResponse.Marked(section, id));
                }
            }

            return Array.AsReadOnly(examples.Distinct(StringComparer.Ordinal).ToArray());
        }
    }
}
