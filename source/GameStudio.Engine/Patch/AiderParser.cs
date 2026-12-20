using System;
using System.Collections.Generic;
using System.Linq;
using GameStudio.Core.Response;

namespace GameStudio.Engine
{
    // Adapted from Aider editblock_coder.py, pinned in ThirdParty/Aider-NOTICE.txt.
    /// <summary>Reads file targets and SEARCH/REPLACE blocks from an Aider response.</summary>
    public static class AiderParser
    {
        public static ParsedPatchDto Parse(string text)
            => Parse(text, null);

        internal static ParsedPatchDto Parse(string text, ISet<string>? knownPaths)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));
            if (string.IsNullOrWhiteSpace(text) || text.Length > PatchRules.MaxCharacters)
                throw PatchRules.Reject(
                    "Supply SEARCH/REPLACE blocks within the 2097152-character limit.");

            var body = PatchRules.Metadata(AiderText.Normalize(text), out var summary);
            var rows = AiderText.Lines(body);
            var lines = rows.Select(AiderText.WithoutEnding).ToArray();
            var responseLines = new int[rows.Count];
            var physicalLine = 1;
            for (var at = 0; at < rows.Count; at++)
            {
                responseLines[at] = physicalLine;
                physicalLine += rows[at].Count(value => value == '\n');
            }

            var operations = new List<PatchOperationDto>();
            var index = 0;
            string? path = null;

            while (index < lines.Length)
            {
                if (AiderSyntax.IsSearch(lines[index]) == false)
                {
                    index++;

                    continue;
                }
                var number = operations.Count + 1;
                var responseLine = responseLines[index];

                var currentPaths = index + 1 < lines.Length && AiderSyntax.IsDivider(lines[index + 1])
                    ? null
                    : knownPaths;

                var filename = Filename(lines, index, currentPaths);
                if (filename != null)
                    path = PatchRules.Path(filename);
                if (path == null)
                    throw PatchRules.Syntax(
                        "Missing document path before SEARCH. Put the exact relative path on its own line before the block.",
                        null, number, responseLine, lines[index], "missing-path");

                var search = new List<string>();
                var replacement = new List<string>();
                index++;

                while (index < lines.Length && AiderSyntax.IsDivider(lines[index]) == false)
                    search.Add(lines[index++]);

                if (index == lines.Length)
                    throw PatchRules.Syntax(
                        "Incomplete SEARCH block: expected ======= before end of response.",
                        path, number, responseLine, null, "incomplete-block");

                index++;
                while (index < lines.Length && AiderSyntax.IsReplace(lines[index]) == false
                    && AiderSyntax.IsDivider(lines[index]) == false)
                    replacement.Add(lines[index++]);

                if (index == lines.Length)
                    throw PatchRules.Syntax(
                        "Incomplete REPLACE block: expected >>>>>>> REPLACE or ======= before end of response.",
                        path, number, responseLine, null, "incomplete-block");

                index++;
                var hunk = new PatchHunkDto(search, replacement, responseLine);
                operations.Add(new PatchOperationDto(PatchOperationKindEnum.Update, path, number, responseLine, new[] { hunk }));

                if (operations.Count > PatchRules.MaxOperations)
                    throw PatchRules.Reject(
                        "Too many SEARCH/REPLACE blocks.");
            }
            if (operations.Count == 0)
                throw PatchRules.Syntax(
                    "No Aider SEARCH/REPLACE blocks found. Use a path followed by <<<<<<< SEARCH, ======= and >>>>>>> REPLACE.",
                    null, null, 1, lines.FirstOrDefault(), "invalid-edit");

            return new ParsedPatchDto(PatchFormatEnum.Aider, summary, body, operations);
        }

        private static string? Filename(IReadOnlyList<string> lines, int head, ISet<string>? knownPaths)
        {
            var candidates = new List<string>();
            for (var at = head - 1; at >= Math.Max(0, head - 3); at--)
            {
                var raw = lines[at];
                var value = AiderText.Trim(raw);
                var fence = value.StartsWith("```", StringComparison.Ordinal);

                if (fence)
                {
                    value = value.TrimStart('`');
                    if (value.Contains('.') == false && value.Contains('/') == false)
                        value = "";
                }
                else
                {
                    value = value.TrimEnd(':').TrimStart('#').Trim().Trim('`').Trim('*');
                }

                // Do not mistake the previous block's terminator for an omitted filename.
                if (value.Length > 0 && value != "..." && AiderSyntax.IsReplace(value) == false
                    && AiderSyntax.IsDivider(value) == false)
                    candidates.Add(value);
                if (raw.StartsWith("```", StringComparison.Ordinal) == false)
                    break;
            }
            // Upstream prefers an explicitly written current path among wrapper candidates.
            // This does not authorize basename/fuzzy guessing or content-based retargeting.
            if (knownPaths != null)
            {
                var exact = candidates.FirstOrDefault(knownPaths.Contains);
                if (exact != null)
                    return exact;
            }

            return candidates.FirstOrDefault(value => value.Contains('.'))
                ?? candidates.FirstOrDefault();
        }
    }
}
