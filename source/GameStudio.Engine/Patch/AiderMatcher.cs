using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace GameStudio.Engine
{
    // Source adaptation: Aider 5dc9490, editblock_coder.py. See ThirdParty/Aider-NOTICE.txt.
    /// <summary>Applies the ordered Aider matching rules to a SEARCH block.</summary>
    internal static class AiderMatcher
    {
        internal static string? Apply(string source, PatchHunkDto hunk, string path, CancellationToken cancellation)
        {
            var before = hunk.ExplicitEncoding
                ? Block(hunk.Search)
                : AiderText.Unwrap(Block(hunk.Search), path);

            var after = hunk.ExplicitEncoding
                ? Block(hunk.Replacement)
                : AiderText.Unwrap(Block(hunk.Replacement), path);

            var whole = AiderText.Normalize(source);
            cancellation.ThrowIfCancellationRequested();

            // Empty (including whitespace-only) SEARCH appends, even to nonempty content.
            if (AiderText.Blank(before))
                return whole + after;

            if (whole.Length > 0 && whole.EndsWith("\n", StringComparison.Ordinal) == false)
                whole += "\n";

            var current = AiderText.Lines(whole, cancellation);
            var search = AiderText.Lines(before, cancellation);
            var replacement = AiderText.Lines(after, cancellation);
            var result = ExactOrIndent(current, search, replacement, cancellation);
            if (result != null)
                return result;

            // One accidental leading blank is upstream's sole blank-line retry.
            if (search.Count > 2 && AiderText.Blank(search[0]))
            {
                result = ExactOrIndent(current, search.Skip(1).ToList(), replacement, cancellation);
                if (result != null)
                    return result;
            }

            return Ellipsis(whole, before, after, cancellation);
        }

        private static string Block(IReadOnlyList<string> lines)
            => lines.Count == 0
                ? ""
                : string.Join("\n", lines) + "\n";

        private static string? ExactOrIndent(
            IReadOnlyList<string> current,
            IReadOnlyList<string> search,
            IReadOnlyList<string> replacement,
            CancellationToken cancellation)
        {
            var exact = First(current, search, cancellation);
            if (exact >= 0)
                return Replace(current, exact, search.Count, replacement);

            var common = search.Concat(replacement).Where(line => AiderText.Blank(line) == false)
                .Select(line => line.Length - AiderText.LeftTrim(line).Length).DefaultIfEmpty(0).Min();

            var expected = Outdent(search, common);
            var inserted = Outdent(replacement, common);
            var normalized = current.Select(AiderText.LeftTrim).ToArray();
            var needle = expected.Select(AiderText.LeftTrim).ToArray();

            // KMP retains first-occurrence semantics without rescanning repeated long prefixes.
            foreach (var at in Matches(normalized, needle, cancellation))
            {
                string? leading = null;
                var uniform = true;
                for (var index = 0; index < expected.Count; index++)
                {
                    if ((index & 1023) == 0)
                        cancellation.ThrowIfCancellationRequested();
                    if (AiderText.Blank(current[at + index]))
                        continue;

                    var line = current[at + index];
                    var length = line.Length - expected[index].Length;
                    // Python's [:negative] slices relative to the end; preserve its active rule.
                    if (length < 0)
                        length = Math.Max(0, line.Length + length);

                    var prefix = line.Substring(0, length);
                    if (leading != null && leading != prefix)
                    {
                        uniform = false;

                        break;
                    }
                    leading = prefix;
                }
                if (uniform == false || leading == null)
                    continue;

                var adjusted = inserted.Select(line => AiderText.Blank(line)
                    ? line
                    : leading + line).ToArray();

                return Replace(current, at, search.Count, adjusted);
            }

            return null;
        }

        private static List<string> Outdent(IEnumerable<string> lines, int count)
            => lines.Select(line => AiderText.Blank(line)
                ? line
                : line.Substring(Math.Min(count, line.Length))).ToList();

        private static int First(IReadOnlyList<string> current, IReadOnlyList<string> search, CancellationToken cancellation)
        {
            foreach (var at in Matches(current, search, cancellation))
                return at;

            return -1;
        }

        private static IEnumerable<int> Matches(
            IReadOnlyList<string> current, IReadOnlyList<string> search, CancellationToken cancellation)
        {
            if (search.Count == 0)
            {
                yield return 0;

                yield break;
            }
            var prefix = new int[search.Count];
            var matched = 0;
            for (var at = 1; at < search.Count; at++)
            {
                if ((at & 1023) == 0)
                    cancellation.ThrowIfCancellationRequested();

                while (matched > 0 && search[at] != search[matched])
                    matched = prefix[matched - 1];
                if (search[at] == search[matched])
                    matched++;

                prefix[at] = matched;
            }
            matched = 0;
            for (var at = 0; at < current.Count; at++)
            {
                if ((at & 1023) == 0)
                    cancellation.ThrowIfCancellationRequested();

                while (matched > 0 && current[at] != search[matched])
                    matched = prefix[matched - 1];
                if (current[at] == search[matched])
                    matched++;
                if (matched != search.Count)
                    continue;

                yield return at - search.Count + 1;
                matched = prefix[matched - 1];
            }
        }

        private static string Replace(IReadOnlyList<string> current, int at, int count, IEnumerable<string> replacement)
            => string.Concat(current.Take(at).Concat(replacement).Concat(current.Skip(at + count)));

        private static string? Ellipsis(string whole, string search, string replacement, CancellationToken cancellation)
        {
            var pattern = @"(^[\s\x1c-\x1f]*\.\.\.\n)";
            var before = Regex.Split(search, pattern, RegexOptions.Multiline | RegexOptions.Singleline);
            var after = Regex.Split(replacement, pattern, RegexOptions.Multiline | RegexOptions.Singleline);
            if (before.Length != after.Length || before.Length == 1)
                return null;

            for (var index = 1; index < before.Length; index += 2)
                if (before[index] != after[index])
                    return null;

            for (var index = 0; index < before.Length; index += 2)
            {
                cancellation.ThrowIfCancellationRequested();
                var part = before[index];
                var inserted = after[index];
                if (part.Length == 0)
                {
                    if (inserted.Length > 0)
                    {
                        if (whole.EndsWith("\n", StringComparison.Ordinal) == false)
                            whole += "\n";

                        whole += inserted;
                    }

                    continue;
                }
                var at = whole.IndexOf(part, StringComparison.Ordinal);
                if (at < 0 || whole.IndexOf(part, at + part.Length, StringComparison.Ordinal) >= 0)
                    return null;

                whole = whole.Substring(0, at) + inserted + whole.Substring(at + part.Length);
            }

            return whole;
        }
    }
}
