using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace GameStudio.Engine
{
    // Adapted from OpenAI Codex seek_sequence.rs, Apache-2.0. See ThirdParty/Codex-NOTICE.txt.
    // Preserve upstream pass priority and first-match selection; KMP avoids quadratic prefixes.
    /// <summary>Searches for a V4A context sequence using the supported fallback order.</summary>
    internal static class V4aSequenceMatcher
    {
        internal static int? Find(IReadOnlyList<TextRowDto> rows, IReadOnlyList<string> pattern,
            int start, bool eof, CancellationToken cancellation)
        {
            if (pattern.Count == 0)
                return start;
            if (pattern.Count > rows.Count)
                return null;

            var searchStart = eof
                ? Math.Max(start, rows.Count - pattern.Count)
                : start;

            for (var pass = 0; pass < 4; pass++)
            {
                cancellation.ThrowIfCancellationRequested();
                var normalized = new string[pattern.Count];
                var prefix = new int[pattern.Count];
                for (var index = 0; index < pattern.Count; index++)
                {
                    if ((index & 1023) == 0)
                        cancellation.ThrowIfCancellationRequested();
                    normalized[index] = Normalize(pattern[index], pass, cancellation);
                }

                var matched = 0;
                for (var index = 1; index < normalized.Length; index++)
                {
                    if ((index & 1023) == 0)
                        cancellation.ThrowIfCancellationRequested();
                    while (matched > 0 && normalized[index] != normalized[matched])
                        matched = prefix[matched - 1];
                    if (normalized[index] == normalized[matched])
                        matched++;

                    prefix[index] = matched;
                }

                matched = 0;
                for (var index = searchStart; index < rows.Count; index++)
                {
                    if ((index & 1023) == 0)
                        cancellation.ThrowIfCancellationRequested();

                    var line = Normalize(rows[index].Text, pass, cancellation);
                    while (matched > 0 && line != normalized[matched])
                        matched = prefix[matched - 1];
                    if (line == normalized[matched])
                        matched++;
                    if (matched == normalized.Length)
                        return index - normalized.Length + 1;
                }
            }

            return null;
        }

        private static string Normalize(string text, int pass, CancellationToken cancellation)
        {
            if (pass == 0)
                return text;

            var start = 0;
            var end = text.Length;
            while (end > start && WhiteSpace(text[end - 1]))
            {
                if ((end & 1023) == 0)
                    cancellation.ThrowIfCancellationRequested();
                end--;
            }
            if (pass >= 2)
            {
                while (start < end && WhiteSpace(text[start]))
                {
                    if ((start & 1023) == 0)
                        cancellation.ThrowIfCancellationRequested();
                    start++;
                }
            }
            if (pass < 3)
                return text.Substring(start, end - start);

            var normalized = new StringBuilder(end - start);
            for (var index = start; index < end; index++)
            {
                if ((index & 1023) == 0)
                    cancellation.ThrowIfCancellationRequested();

                var value = text[index];
                if (value is >= '\u2010' and <= '\u2015' or '\u2212')
                    value = '-';
                else if (value is >= '\u2018' and <= '\u201B')
                    value = '\'';
                else if (value is >= '\u201C' and <= '\u201F')
                    value = '"';
                else if (value is '\u00A0' or >= '\u2002' and <= '\u200A' or '\u202F' or '\u205F' or '\u3000')
                    value = ' ';

                normalized.Append(value);
            }

            return normalized.ToString();
        }

        // Rust char::is_whitespace uses Unicode White_Space, not runtime/culture-specific trim rules.
        private static bool WhiteSpace(char value)
            => value is >= '\u0009' and <= '\u000D' or '\u0020' or '\u0085' or '\u00A0' or '\u1680'
                or >= '\u2000' and <= '\u200A' or '\u2028' or '\u2029' or '\u202F' or '\u205F' or '\u3000';
    }
}
