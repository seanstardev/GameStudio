using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;

namespace GameStudio.Engine
{
    // Rejection-only evidence: one completely checked eligible region, never an applied match.
    /// <summary>Describes the source context around a failed V4A match.</summary>
    internal static class V4aContextFeedback
    {
        internal static string? Describe(IReadOnlyList<TextRowDto> current, PatchHunkDto hunk, int cursor, CancellationToken cancellation)
        {
            var search = hunk.Search;
            var bodyLines = hunk.SearchResponseLines;
            if (search.Count == 0 || search.Count > 4096 || bodyLines.Count != search.Count || hunk.EndOfFile)
                return null;
            if (current.Count - cursor + search.Count > 200000)
                return null;
            long characters = 0;
            var comparisons = 0;
            var pattern = new List<ComparisonRowDto>();
            var source = new List<ComparisonRowDto>();

            ComparisonRowDto? Row(string text, int line)
            {
                characters += text.Length;
                if (characters > 2097152)
                    return null;
                var leading = 0;
                var end = text.Length;
                while (leading < text.Length && (text[leading] == ' ' || text[leading] == '\t'))
                    leading++;
                while (end > 0 && (text[end - 1] == ' ' || text[end - 1] == '\t'))
                    end--;

                return new ComparisonRowDto(line, text.Substring(0, leading), text.Substring(end),
                    text.Substring(leading, Math.Max(0, end - leading)));
            }

            for (var line = 0; line < search.Count; line++)
            {
                cancellation.ThrowIfCancellationRequested();
                var item = Row(search[line], line);
                if (item == null)
                    return null;
                if (item.Key.Length > 0)
                    pattern.Add(item);
            }
            // Boundary blanks have no uniquely provable extent; never guess them.
            if (pattern.Count == 0 || pattern[0].Line != 0 || pattern[pattern.Count - 1].Line != search.Count - 1)
                return null;
            for (var line = cursor; line < current.Count; line++)
            {
                cancellation.ThrowIfCancellationRequested();
                var item = Row(current[line].Text, line);
                if (item == null)
                    return null;
                if (item.Key.Length > 0)
                    source.Add(item);
            }
            int? found = null;
            for (var at = 0; at + pattern.Count <= source.Count; at++)
            {
                cancellation.ThrowIfCancellationRequested();
                var matches = true;
                for (var index = 0; index < pattern.Count; index++)
                {
                    characters += pattern[index].Key.Length + source[at + index].Key.Length;
                    if (++comparisons > 200000 || characters > 2097152)
                        return null;
                    if (pattern[index].Key != source[at + index].Key)
                    {
                        matches = false;
                        break;
                    }
                }
                if (matches)
                {
                    if (found.HasValue)
                        return null;
                    found = at;
                }
            }
            if (found.HasValue == false)
                return null;
            var edge = false;
            var blank = false;
            string? first = null;
            for (var index = 0; index < pattern.Count; index++)
            {
                var expected = pattern[index];
                var actual = source[found.Value + index];
                if (index > 0)
                {
                    var previous = pattern[index - 1];
                    var priorSource = source[found.Value + index - 1];
                    var expectedBlanks = expected.Line - previous.Line - 1;
                    var actualBlanks = actual.Line - priorSource.Line - 1;
                    if (expectedBlanks != actualBlanks)
                    {
                        blank = true;

                        first ??= "Between context at response body lines " + bodyLines[previous.Line] + " and " + bodyLines[expected.Line]
                            + ", patch has " + Count(expectedBlanks, "blank line") + "; working file has " + actualBlanks + ".";
                    }
                    else
                    {
                        for (var gap = 1; gap <= expectedBlanks; gap++)
                        {
                            var before = search[previous.Line + gap];
                            var after = current[priorSource.Line + gap].Text;
                            if (before != after)
                            {
                                blank = true;

                                first ??= "Blank-line whitespace at response body line " + bodyLines[previous.Line + gap] + ": " + Whitespace(before)
                                    + "; original source line " + (priorSource.Line + gap + 1) + ": " + Whitespace(after) + ".";
                            }
                        }
                    }
                }
                if (expected.Leading != actual.Leading)
                {
                    edge = true;

                    first ??= "Leading whitespace after the patch prefix at response body line " + bodyLines[expected.Line] + ": "
                        + Whitespace(expected.Leading) + "; original source line " + (actual.Line + 1) + ": " + Whitespace(actual.Leading) + ".";
                }
                if (expected.Trailing != actual.Trailing)
                {
                    edge = true;

                    first ??= "Trailing whitespace after the patch prefix at response body line " + bodyLines[expected.Line] + ": "
                        + Whitespace(expected.Trailing) + "; original source line " + (actual.Line + 1) + ": " + Whitespace(actual.Trailing) + ".";
                }
            }
            if (first == null)
                return null;

            var allowance = edge && blank
                ? "edge whitespace and blank-line spacing"
                : edge
                    ? "leading/trailing whitespace"
                    : "blank-line spacing";

            var start = source[found.Value].Line + 1;
            var finish = source[found.Value + pattern.Count - 1].Line + 1;

            var region = start == finish
                ? "line " + start
                : "lines " + start + "–" + finish;

            return "Context matches original source " + region + " only when " + allowance + " is ignored. " + first + " Copy that source context exactly.";
        }

        private static string Whitespace(string text)
        {
            if (text.Length == 0)
                return "none";
            if (text.All(character => character == ' '))
                return Count(text.Length, "space");
            if (text.All(character => character == '\t'))
                return Count(text.Length, "tab");
            var excerpt = text.Substring(0, Math.Min(24, text.Length));

            var suffix = text.Length > 24
                ? "… (" + text.Length + " characters)"
                : "";

            return JsonSerializer.Serialize(excerpt, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + suffix;
        }

        private static string Count(int count, string noun)
        {
            if (count == 1)
                return "1 " + noun;

            return count + " " + noun + "s";
        }

        private sealed class ComparisonRowDto
        {
            internal int Line { get; }
            internal string Leading { get; }
            internal string Trailing { get; }
            internal string Key { get; }

            internal ComparisonRowDto(int line, string leading, string trailing, string key)
            {
                Line = line;
                Leading = leading;
                Trailing = trailing;
                Key = key;
            }
        }
    }
}
