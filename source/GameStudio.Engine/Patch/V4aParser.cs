using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace GameStudio.Engine
{
    // Adapted from Codex parser.rs / streaming_parser.rs at 494c43b, Apache-2.0.
    // Source coordinates retain the original response lines, including outer framing.
    /// <summary>Parses V4A file operations and their context blocks.</summary>
    public static class V4aParser
    {
        private static readonly char[] Whitespace = "\t\n\v\f\r \u0085\u00A0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u2028\u2029\u202F\u205F\u3000".ToCharArray();

        public static ParsedPatchDto Parse(string text)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));
            if (string.IsNullOrWhiteSpace(text) || text.Length > PatchRules.MaxCharacters)
                throw PatchRules.Reject(
                    "Supply a complete V4A patch within the 2097152-character limit.");

            var body = PatchRules.Metadata(text, out var summary);
            var lines = body.Split('\n');
            var first = 0;
            var last = lines.Length - 1;
            while (first <= last && Trim(lines[first]).Length == 0)
                first++;
            while (last >= first && Trim(lines[last]).Length == 0)
                last--;

            if (first < last && Heredoc(lines[first]) && lines[last].EndsWith("EOF", StringComparison.Ordinal) && last - first >= 3)
            {
                first++;
                last--;
            }
            if (first > last || Trim(lines[first]) != "*** Begin Patch")
                throw PatchRules.Syntax("V4A must start with *** Begin Patch.", null, null, first + 1, At(lines, first));
            if (Trim(lines[last]) != "*** End Patch")
                throw PatchRules.Syntax(
                    "Missing *** End Patch or unexpected text after it. Put optional GAMESTUDIO_DIFF_SUMMARY: after *** End Patch and before the routing END marker.",
                    null, null, last + 1, At(lines, last));

            var operations = new List<PatchOperationDto>();
            var index = first + 1;
            var hunkCount = 0;
            string? environment = null;
            while (index < last)
            {
                var heading = Trim(lines[index]);
                if (operations.Count == 0 && heading.StartsWith("*** Environment ID:", StringComparison.Ordinal))
                {
                    var value = Trim(heading.Substring(19));
                    if (environment != null || value.Length == 0)
                        throw Bad(lines, index, null, operations.Count + 1,
                            "Environment ID must be nonempty and specified at most once.");

                    // Compatibility metadata only. Studio routing is exclusively the outer binding.
                    environment = value;
                    index++;
                    continue;
                }
                var match = Regex.Match(heading, "^\\*\\*\\* (Add|Update|Delete) File: (.*)$");
                var number = operations.Count + 1;
                var responseLine = index + 1;
                if (match.Success == false)
                    throw Bad(lines, index, null, number,
                        "Expected *** Add File:, *** Update File: or *** Delete File:.");

                var path = PatchRules.Path(match.Groups[2].Value);

                var kind = match.Groups[1].Value == "Add"
                    ? PatchOperationKindEnum.Add
                    : match.Groups[1].Value == "Delete"
                        ? PatchOperationKindEnum.Delete
                        : PatchOperationKindEnum.Update;

                index++;
                var added = new List<string>();
                IReadOnlyList<PatchHunkDto> hunks = Array.Empty<PatchHunkDto>();
                string? move = null;
                if (kind == PatchOperationKindEnum.Add)
                {
                    while (index < last && Header(Trim(lines[index])) == false)
                    {
                        if (lines[index].StartsWith("+", StringComparison.Ordinal) == false)
                            throw Bad(lines, index, path, number,
                                "Every new-file content line must start with +, including blank lines.");

                        added.Add(lines[index++].Substring(1));
                    }
                }
                else if (kind == PatchOperationKindEnum.Update)
                {
                    hunks = Update(lines, ref index, last, path, number, ref hunkCount, out move);
                }
                operations.Add(new PatchOperationDto(kind, path, number, responseLine, hunks, added, move));
                if (operations.Count > PatchRules.MaxOperations)
                    throw Bad(lines, responseLine - 1, path, number, "Too many file operations.");
            }

            return new ParsedPatchDto(PatchFormatEnum.V4a, summary, body, operations, environment);
        }

        internal static bool LooksLike(string text)
        {
            var start = text.TrimStart('\uFEFF').TrimStart(Whitespace);
            var first = start.Split('\n')[0].TrimEnd('\r');

            return start.StartsWith("*** Begin Patch", StringComparison.Ordinal) || Heredoc(first);
        }

        private static IReadOnlyList<PatchHunkDto> Update(string[] lines, ref int index, int last,
            string path, int number, ref int total, out string? move)
        {
            var hunks = new List<PatchHunkDto>();
            var search = new List<string>();
            var replacement = new List<string>();
            var locations = new List<int>();
            var contexts = new List<PatchContextLineDto>();
            string? anchor = null;
            move = null;
            var eof = false;
            var active = false;
            var opening = index + 1;

            var allowedHunks = PatchRules.MaxOperations - total;

            void Finish(int detected)
            {
                if (active == false || search.Count == 0 && replacement.Count == 0)
                    throw Bad(lines, detected, path, number,
                        "An update hunk must contain source lines.", hunks.Count + 1);

                if (hunks.Count >= allowedHunks)
                    throw Bad(lines, detected, path, number, "Too many hunks across this response.");

                hunks.Add(new PatchHunkDto(search, replacement, opening, anchor, eof, locations, contexts));
                search.Clear();
                replacement.Clear();
                locations.Clear();
                contexts.Clear();
            }

            while (index < last)
            {
                var line = lines[index];
                var structural = line.TrimEnd(Whitespace);
                if (Header(structural))
                    break;
                if (eof && structural.Length == 0)
                {
                    index++;
                    continue;
                }
                var marker = structural == "@@" || structural.StartsWith("@@ ", StringComparison.Ordinal);
                if (eof && marker == false)
                    throw Bad(lines, index, path, number,
                        "After *** End of File, start another hunk with @@ or finish the file operation.", hunks.Count + 1);
                if (active == false && move == null && structural.StartsWith("*** Move to: ", StringComparison.Ordinal))
                {
                    move = PatchRules.Path(structural.Substring(13));
                    index++;
                    continue;
                }
                if (marker)
                {
                    if (active)
                        Finish(index);

                    active = true;
                    eof = false;
                    opening = index + 1;

                    anchor = structural == "@@"
                        ? null
                        : structural.Substring(3);

                    index++;
                    continue;
                }
                if (structural == "*** End of File")
                {
                    if (active == false || search.Count == 0 && replacement.Count == 0)
                        throw Bad(lines, index, path, number,
                            "An EOF assertion requires a nonempty hunk.", hunks.Count + 1);

                    eof = true;
                    index++;
                    continue;
                }

                var prefix = line.Length == 0
                    ? ' '
                    : line[0];

                if (prefix != ' ' && prefix != '-' && prefix != '+')
                    throw Bad(lines, index, path, number,
                        "Each nonblank hunk line needs one leading space (unchanged), - (remove) or + (add).", hunks.Count + 1);
                if (active == false)
                {
                    active = true;
                    opening = index + 1;
                }

                var content = line.Length == 0
                    ? ""
                    : line.Substring(1);

                if (prefix == ' ')
                    contexts.Add(new PatchContextLineDto(search.Count, replacement.Count));
                if (prefix != '+')
                {
                    search.Add(content);
                    locations.Add(index + 1);
                }
                if (prefix != '-')
                    replacement.Add(content);
                index++;
            }
            Finish(index);
            total += hunks.Count;
            if (total > PatchRules.MaxOperations)
                throw Bad(lines, index, path, number, "Too many hunks across this response.");

            return hunks.AsReadOnly();
        }

        private static string Trim(string text)
            => text.Trim(Whitespace);

        private static bool Heredoc(string text)
            => text == "<<EOF" || text == "<<'EOF'" || text == "<<\"EOF\"";

        private static bool Header(string text)
            => text.StartsWith("*** Add File: ", StringComparison.Ordinal)
                || text.StartsWith("*** Update File: ", StringComparison.Ordinal)
                || text.StartsWith("*** Delete File: ", StringComparison.Ordinal);

        private static string? At(IReadOnlyList<string> lines, int index)
            => index >= 0 && index < lines.Count
                ? lines[index]
                : null;

        private static PatchRejectedException Bad(IReadOnlyList<string> lines, int index, string? path,
            int number, string message, int? hunk = null)
            => PatchRules.Syntax(message + " Detected at response body line " + (index + 1) + ".",
                path, number, index + 1, At(lines, index), hunk: hunk);
    }
}
