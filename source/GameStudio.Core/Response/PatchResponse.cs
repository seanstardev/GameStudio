using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GameStudio.Core.Response
{
    /// <summary>Extracts the marked patch body from a provider reply for subsequent validation.</summary>
    public static class PatchResponse
    {
        /// <summary>Returns up to seventeen distinct nonempty bodies with complete, exact routing markers.</summary>
        public static IReadOnlyList<string> Marked(string text, string id)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));
            if (id == null)
                throw new ArgumentNullException(nameof(id));
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("A response binding ID is required.", nameof(id));

            var begin = "GAMESTUDIO_DIFF_BEGIN:" + id;
            var end = "GAMESTUDIO_DIFF_END:" + id;
            var pattern = @"(?m)^" + Regex.Escape(begin) + @"\r?\n([\s\S]*?)(?=^" + Regex.Escape(end) + @"(?:\r?$))";

            return Array.AsReadOnly(Regex.Matches(text, pattern).Cast<Match>()
                .Select(match => match.Groups[1].Value).Where(value => string.IsNullOrWhiteSpace(value) == false).Distinct(StringComparer.Ordinal).Take(17).ToArray());
        }

        /// <summary>Removes a transport BOM and normalizes CRLF without changing source indentation.</summary>
        public static string Normalize(string text)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));

            return text.TrimStart('\uFEFF').Replace("\r\n", "\n");
        }

        /// <summary>Excludes an optional trailing history label from edit identity, preserving source lines.</summary>
        public static string WithoutSummary(string text)
        {
            var lines = Normalize(text).Split('\n');
            var last = lines.Length - 1;
            while (last >= 0 && IsFraming(lines[last]))
                last--;
            var before = last - 1;
            while (before >= 0 && IsFraming(lines[before]))
                before--;
            if (last >= 0 && before >= 0 && ((AiderSyntax.IsReplace(lines[before]) || AiderSyntax.IsDivider(lines[before])) || lines[before].Trim() == "*** End Patch")
                && lines[last].StartsWith("GAMESTUDIO_DIFF_SUMMARY:", StringComparison.Ordinal))
                lines[last] = "";

            return string.Join("\n", lines);
        }

        private static bool IsFraming(string line)
            => line.Length == 0 || Regex.IsMatch(line, @"^`{3,}(?:[a-zA-Z0-9_-]+)?$");
    }
}
