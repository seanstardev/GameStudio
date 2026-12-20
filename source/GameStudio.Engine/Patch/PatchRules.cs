using System;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameStudio.Core.Response;

namespace GameStudio.Engine
{
    /// <summary>Enforces shared patch syntax, metadata and target-path constraints.</summary>
    internal static class PatchRules
    {
        // The original limit measures UTF-16 code units, not UTF-8 bytes.
        internal const int MaxCharacters = 2097152;
        internal const int MaxOperations = 4096;
        internal const string SourceHelp = "Use the source already supplied; ask for sources only if you need them.";
        internal const string SummaryPrefix = "GAMESTUDIO_DIFF_SUMMARY:";

        internal static bool IsFence(string line)
            => Regex.IsMatch(line, "^`{3,}(?:[a-zA-Z0-9_-]+)?$");

        internal static string Metadata(string text, out string summary)
        {
            var lines = PatchResponse.Normalize(text).Split('\n');
            var last = lines.Length - 1;

            while (last >= 0 && (lines[last].Length == 0 || IsFence(lines[last])))
                last--;

            var before = last - 1;

            while (before >= 0 && (lines[before].Length == 0 || IsFence(lines[before])))
                before--;

            summary = "Source update";

            if (last >= 0 && before >= 0 && lines[last].StartsWith(SummaryPrefix, StringComparison.Ordinal)
                && ((AiderSyntax.IsReplace(lines[before]) || AiderSyntax.IsDivider(lines[before])) || lines[before].Trim() == "*** End Patch"))
            {
                var label = lines[last].Substring(SummaryPrefix.Length).Trim();

                if (label.Length > 0 && label.Length <= 180 && Regex.IsMatch(label, "[\\x00-\\x1f\\x7f\\u2028\\u2029]") == false)
                    summary = label;

                lines[last] = "";
            }

            return string.Join("\n", lines);
        }

        internal static string Path(string value)
        {
            var reserved = value == "game.html" || GameApi.IsProtectedPath(value)
                || value == "agent-reference.txt";

            var invalid = value.Length == 0 || value != value.Trim()
                || Regex.IsMatch(value, "[\\\\:\\x00-\\x1f\\x7f]") || reserved
                || Regex.IsMatch(value, "^(diffs|state|studio|checkpoint|checkpoints|storage|user|resource|resources|source-exports)/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            foreach (var part in value.Split('/'))
            {
                invalid |= part.Length == 0 || part == "." || part == ".."
                    || Regex.IsMatch(part, "[. ]$")
                    || Regex.IsMatch(part, "^(con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }

            if (invalid)
                throw Reject("Forbidden embedded document path.", value, code: "unsafe-path");

            return value;
        }

        internal static PatchRejectedException Reject(
            string message,
            string? path = null,
            int? block = null,
            string code = "invalid-edit",
            int? matches = null,
            int? responseLine = null,
            int? sourceLine = null,
            int? sourceEndLine = null,
            int? hunk = null)
        {
            var prefix = "";

            if (string.IsNullOrEmpty(path) == false)
            {
                prefix = path;
                if (block.HasValue)
                    prefix += " block " + block.Value;

                prefix += ": ";
            }

            return new PatchRejectedException(prefix + message, new PatchDiagnosticDto(
                code, path, block, responseLine, sourceLine, sourceEndLine, matches: matches, hunk: hunk));
        }

        // Bounded patch excerpts explain syntax errors. Source excerpts never enter metadata.
        internal static PatchRejectedException Syntax(
            string message,
            string? path,
            int? block,
            int responseLine,
            string? received,
            string code = "malformed-delimiter",
            int? hunk = null)
        {
            var detail = "end of response";

            if (received != null)
            {
                var excerpt = received.Substring(0, Math.Min(120, received.Length));

                if (received.Length == 0)
                {
                    detail = "an empty line (no prefix)";
                }
                else
                {
                    detail = JsonSerializer.Serialize(excerpt, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

                    if (received.Length > 120)
                        detail += " (excerpt)";
                }
            }

            return Reject(message + " Received: " + detail + ".", path, block, code, responseLine: responseLine, hunk: hunk);
        }
    }
}
