using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace GameStudio.Engine
{
    /// <summary>Handles whitespace, line endings and wrappers according to the Aider matching rules.</summary>
    internal static class AiderText
    {
        // Aider reads ordinary text through universal-newline IO. Container text has no IO adapter.
        internal static string Normalize(string text)
            => text.Replace("\r\n", "\n").Replace('\r', '\n');

        internal static bool White(char value)
            => char.IsWhiteSpace(value) || value >= '\x1c' && value <= '\x1f';

        internal static string LeftTrim(string text)
        {
            var index = 0;
            while (index < text.Length && White(text[index]))
                index++;

            return text.Substring(index);
        }

        internal static string Trim(string text)
        {
            var start = LeftTrim(text);
            var end = start.Length;
            while (end > 0 && White(start[end - 1]))
                end--;

            return start.Substring(0, end);
        }

        internal static bool Blank(string text)
            => LeftTrim(text).Length == 0;

        internal static List<string> Lines(string text, CancellationToken cancellation = default)
        {
            var lines = new List<string>();
            var start = 0;
            for (var index = 0; index < text.Length; index++)
            {
                if ((index & 1023) == 0)
                    cancellation.ThrowIfCancellationRequested();

                var value = text[index];
                if (value != '\n' && value != '\r' && value != '\v' && value != '\f'
                    && value != '\x1c' && value != '\x1d' && value != '\x1e'
                    && value != '\x85' && value != '\u2028' && value != '\u2029')
                    continue;

                if (value == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                    index++;

                lines.Add(text.Substring(start, index + 1 - start));
                start = index + 1;
            }
            if (start < text.Length)
                lines.Add(text.Substring(start));

            return lines;
        }

        internal static string Unwrap(string text, string path)
        {
            if (text.Length == 0)
                return text;

            var lines = Lines(text).Select(WithoutEnding).ToList();
            var filename = path.Substring(path.LastIndexOf('/') + 1);
            if (lines.Count > 0 && Trim(lines[0]).EndsWith(filename, StringComparison.Ordinal))
                lines.RemoveAt(0);

            // Upstream indexes an empty wrapper here; retain a valid empty result instead.
            if (lines.Count > 0 && lines[0].StartsWith("```", StringComparison.Ordinal)
                && lines[lines.Count - 1].StartsWith("```", StringComparison.Ordinal))
                lines = lines.Skip(1).Take(Math.Max(0, lines.Count - 2)).ToList();

            var result = string.Join("\n", lines);

            return result.Length == 0 || result.EndsWith("\n", StringComparison.Ordinal)
                ? result
                : result + "\n";
        }

        internal static string WithoutEnding(string line)
        {
            if (line.EndsWith("\r\n", StringComparison.Ordinal))
                return line.Substring(0, line.Length - 2);
            if (line.Length > 0 && "\n\r\v\f\x1c\x1d\x1e\x85\u2028\u2029".IndexOf(line[line.Length - 1]) >= 0)
                return line.Substring(0, line.Length - 1);

            return line;
        }
    }
}
