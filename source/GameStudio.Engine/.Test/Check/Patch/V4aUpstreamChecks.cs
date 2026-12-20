using System;
using System.Collections.Generic;
using System.Linq;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    // Source-derived reference: OpenAI Codex 494c43b, seek_sequence.rs (Apache-2.0).
    // Deliberately uses upstream's simple nested loops, independent of production KMP.
    internal static class V4aUpstreamChecks
    {
        internal static void Run()
        {
            Equal("foo\nbar\nbaz\n", "bar\nbaz", "foo\nnew\n");
            Equal("foo   \nbar\t\t\n", "foo\nbar", "new\n");
            Equal("    foo   \n   bar\t\n", "foo\nbar", "new\n");
            Program.Check(Reference("just one line\n", Operation("too", "many", "lines")) == null,
                "Upstream pattern longer than source rejects");
            Program.Rejected(() => TextPatcher.ApplyV4a("just one line\n", Operation("too", "many", "lines")));
            Equal(" old\nold\n", "old", " old\nnew\n");
            Equal("old  \nold\t\n", "old", "new\nold\t\n");
            Equal(" old\nold  \n", "old", " old\nnew\n");
            Equal("old\nold\n", "old", "new\nold\n");
            Equal("a\n \nb\n", "a\n\nb", "new\n");

            var folds = new Dictionary<char, char>();
            foreach (var value in "\u2010\u2011\u2012\u2013\u2014\u2015\u2212")
                folds.Add(value, '-');
            foreach (var value in "\u2018\u2019\u201A\u201B")
                folds.Add(value, '\'');
            foreach (var value in "\u201C\u201D\u201E\u201F")
                folds.Add(value, '"');
            foreach (var value in "\u00A0\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u202F\u205F\u3000")
                folds.Add(value, ' ');
            foreach (var pair in folds)
            {
                Equal("a" + pair.Key + "b\n", "a" + pair.Value + "b", "new\n");
                Equal("a" + pair.Value + "b\n", "a" + pair.Key + "b", "new\n");
            }
            foreach (var value in "\t\v\f\u0085\u00A0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u2028\u2029\u202F\u205F\u3000")
                Equal(value + "old" + value + "\n", "old", "new\n");
            foreach (var source in new[] { "a  b\n", "a\tb\n", "a\u200Bb\n", "a\u2000b\n", "a\uFEFFb\n" })
                Program.Rejected(() => TextPatcher.ApplyV4a(source, Operation("a b")));
            Program.Rejected(() => TextPatcher.ApplyV4a("OLD\n", Operation("old")));
            Program.Rejected(() => TextPatcher.ApplyV4a("prefix old suffix\n", Operation("old")));
            Program.Rejected(() => TextPatcher.ApplyV4a("a\nb\n", Operation("a", "", "b")));

            var anchored = new PatchOperationDto(PatchOperationKindEnum.Update, "x.txt", 1, 2,
                new[] { new PatchHunkDto(new[] { "old" }, new[] { "new" }, 3, "anchor") });

            Program.Check(TextPatcher.ApplyV4a(" anchor \n old\nanchor\n old\n", anchored)
                == " anchor \n old\nanchor\nnew\n", "Anchor uses strongest pass before first position");

            var eof = new PatchOperationDto(PatchOperationKindEnum.Update, "x.txt", 1, 2,
                new[] { new PatchHunkDto(new[] { "old" }, new[] { "new" }, 3, endOfFile: true) });

            Program.Check(TextPatcher.ApplyV4a("old\n old\n", eof) == "old\nnew\n", "EOF matches suffix only");
            Program.Rejected(() => TextPatcher.ApplyV4a("old\nlast\n", eof));
            Equal("old\n", "old\n", "new\n");

            var patch = V4aParser.Parse("*** Begin Patch\n*** Update File: x.txt\n@@\n keep\n-old\n+  literal  \n tail\n*** End Patch").Operations[0];
            Program.Check(TextPatcher.ApplyV4a("\tkeep \r\n old \n  tail\r\n", patch)
                == "\tkeep \r\n  literal  \r\n  tail\r\n", "Fallback preserves context text and mixed terminators; additions remain literal");
            var explicitEdit = V4aParser.Parse("*** Begin Patch\n*** Update File: x.txt\n@@\n-keep\n+keep\n*** End Patch").Operations[0];
            Program.Check(TextPatcher.ApplyV4a(" keep\n", explicitEdit) == "keep\n",
                "Explicit removal and addition are not inferred to be unchanged context");
            Program.Check(TextPatcher.ApplyV4a("\tkeep \r\n old \n  tail", patch)
                == "\tkeep \r\n  literal  \r\n  tail\r\n", "Upstream finalization supplies the missing final terminator");

            var contexts = new List<PatchContextLineDto> { new(0, 0) };
            var guarded = new PatchHunkDto(new[] { "keep" }, new[] { "keep" }, 3, null, false, null, contexts);

            contexts.Clear();
            Program.Check(guarded.ContextLines.Count == 1, "Context metadata is copied at the API boundary");
            Program.Expect<ArgumentOutOfRangeException>(() => new PatchContextLineDto(-1, 0));
            Program.Expect<ArgumentOutOfRangeException>(() => new PatchContextLineDto(0, -1));
            Program.Expect<ArgumentException>(() => new PatchHunkDto(new[] { "a" }, new[] { "b" }, 3,
                null, false, null, new[] { new PatchContextLineDto(0, 0) }));
            Program.Expect<ArgumentException>(() => new PatchHunkDto(new[] { "a" }, new[] { "a" }, 3,
                null, false, null, new[] { new PatchContextLineDto(1, 0) }));
            Program.Expect<ArgumentException>(() => new PatchHunkDto(new[] { "a" }, new[] { "a" }, 3,
                null, false, null, new[] { new PatchContextLineDto(0, 0), new PatchContextLineDto(0, 0) }));

            var largeSource = string.Concat(Enumerable.Repeat(" a \n", 120000)) + " b \n";
            var largeSearch = Enumerable.Repeat("a", 12000).Concat(new[] { "b" }).ToArray();
            var expectedLarge = string.Concat(Enumerable.Repeat(" a \n", 108000)) + "new\n";
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var largeResult = TextPatcher.ApplyV4a(largeSource, Operation(largeSearch));

            Program.Check(largeResult == expectedLarge && clock.Elapsed < TimeSpan.FromSeconds(10),
                "Fallback long repeated prefixes remain linear and finish within ten seconds");
            Console.WriteLine("V4A fallback 120k lines / 12k pattern: " + clock.ElapsedMilliseconds + " ms");

            var random = new Random(412);
            var alphabet = new[] { "a", " a", "a ", "a\t", "b", " b ", "a-b", "a\u2014b", "", " " };
            for (var trial = 0; trial < 1500; trial++)
            {
                var source = string.Join("\n", Enumerable.Range(0, random.Next(1, 16)).Select(_ => alphabet[random.Next(alphabet.Length)])) + "\n";
                var search = Enumerable.Range(0, random.Next(1, 5)).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray();
                var operation = Operation(search);
                var expected = Reference(source, operation);
                if (expected == null)
                    Program.Rejected(() => TextPatcher.ApplyV4a(source, operation));
                else
                    Program.Check(TextPatcher.ApplyV4a(source, operation) == expected, "Upstream loop/KMP differential trial " + trial);
            }
        }

        internal static string? Reference(string source, PatchOperationDto operation)
        {
            // Fixture replay uses LF/CRLF and DTOs without explicit unchanged-context metadata.
            var ending = source.Contains("\r\n", StringComparison.Ordinal)
                ? "\r\n"
                : "\n";

            var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
            if (source.EndsWith('\n') || source.Length == 0)
                lines.RemoveAt(lines.Count - 1);
            var cursor = 0;
            var changes = new List<(int At, int Count, string[] Added)>();
            foreach (var hunk in operation.Hunks)
            {
                if (hunk.Anchor != null)
                {
                    var anchor = Seek(lines, new[] { hunk.Anchor }, cursor, false);
                    if (anchor == null)
                        return null;
                    cursor = anchor.Value + 1;
                }
                var old = hunk.Search.ToArray();
                var added = hunk.Replacement.ToArray();
                if (old.Length == 0)
                {
                    changes.Add((lines.Count, 0, added));
                    continue;
                }
                var at = Seek(lines, old, cursor, hunk.EndOfFile);
                if (at == null && old[^1] == "")
                {
                    old = old[..^1];
                    if (added.Length > 0 && added[^1] == "")
                        added = added[..^1];
                    at = Seek(lines, old, cursor, hunk.EndOfFile);
                }
                if (at == null)
                    return null;
                changes.Add((at.Value, old.Length, added));
                cursor = at.Value + old.Length;
            }
            var result = new List<string>();
            var copied = 0;
            foreach (var change in changes.OrderBy(change => change.At))
            {
                result.AddRange(lines.Skip(copied).Take(change.At - copied));
                result.AddRange(change.Added);
                copied = change.At + change.Count;
            }
            result.AddRange(lines.Skip(copied));

            var suffix = result.Count > 0
                ? ending
                : "";

            return string.Join(ending, result) + suffix;
        }

        private static int? Seek(IReadOnlyList<string> lines, IReadOnlyList<string> pattern, int start, bool eof)
        {
            if (pattern.Count == 0)
                return start;
            if (pattern.Count > lines.Count)
                return null;

            var first = eof
                ? Math.Max(start, lines.Count - pattern.Count)
                : start;

            for (var pass = 0; pass < 4; pass++)
                for (var at = first; at <= lines.Count - pattern.Count; at++)
                    if (pattern.Select((line, index) => Normalize(lines[at + index], pass) == Normalize(line, pass)).All(equal => equal))
                        return at;
            return null;
        }

        private static string Normalize(string text, int pass)
        {
            if (pass == 0)
                return text;
            const string white = "\t\n\v\f\r \u0085\u00A0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u2028\u2029\u202F\u205F\u3000";

            var trimmed = pass == 1
                ? text.TrimEnd(white.ToCharArray())
                : text.Trim(white.ToCharArray());

            if (pass < 3)
                return trimmed;
            return string.Concat(trimmed.Select(Fold));
        }

        private static char Fold(char value)
        {
            if ("\u2010\u2011\u2012\u2013\u2014\u2015\u2212".Contains(value))
                return '-';
            if ("\u2018\u2019\u201A\u201B".Contains(value))
                return '\'';
            if ("\u201C\u201D\u201E\u201F".Contains(value))
                return '"';
            if ("\u00A0\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u202F\u205F\u3000".Contains(value))
                return ' ';

            return value;
        }

        private static PatchOperationDto Operation(params string[] search)
            => new(PatchOperationKindEnum.Update, "x.txt", 1, 2, new[] { new PatchHunkDto(search, new[] { "new" }, 3) });

        private static void Equal(string source, string search, string expected)
            => Program.Check(TextPatcher.ApplyV4a(source, Operation(search.Split('\n'))) == expected, "Upstream matching/output vector");
    }
}
