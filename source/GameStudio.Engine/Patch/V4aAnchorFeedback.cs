using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;

namespace GameStudio.Engine
{
    // Diagnostic-only evidence after upstream matching fails; never supplies an application location.
    /// <summary>Describes a missing V4A anchor so the next edit can target the correct source region.</summary>
    internal static class V4aAnchorFeedback
    {
        private const int MaximumRows = 200000;
        private const int MaximumCharacters = 2097152;
        private const int MaximumExcerpt = 512;

        internal static PatchRejectedException Missing(
            IReadOnlyList<TextRowDto> rows,
            PatchHunkDto hunk,
            PatchOperationDto operation,
            int cursor,
            int number,
            CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();

            var message = "The @@ source-line anchor was not found after V4A matching fallbacks. ";
            var anchor = hunk.Anchor;
            var found = PartialLine(rows, anchor, cursor, cancellation);

            if (found.HasValue && anchor != null)
            {
                var line = found.Value + 1;
                var source = rows[found.Value].Text;

                message += "The supplied anchor matches only part of original source line " + line
                    + ". An @@ anchor must contain a complete physical source line, not a prefix or substring. ";

                if (source.Length <= MaximumExcerpt)
                {
                    message += "Received anchor (JSON-escaped): " + Quote(anchor)
                        + ". Complete source line " + line + " (JSON-escaped): " + Quote(source)
                        + ". Decode the quoted text and use the complete source line after @@. ";
                }
                else
                {
                    message += "The complete line is too long to quote here; copy it from the supplied document. ";
                }

                message += "Context after the anchor starts on the following source line. "
                    + "Do not split one source line between the @@ anchor and a context line. ";
            }

            return PatchRules.Reject(
                message + PatchRules.SourceHelp,
                operation.Path,
                operation.Number,
                "search-not-found",
                0,
                hunk.ResponseLine,
                sourceLine: found + 1,
                sourceEndLine: found + 1,
                hunk: number);
        }

        private static int? PartialLine(
            IReadOnlyList<TextRowDto> rows,
            string? anchor,
            int cursor,
            CancellationToken cancellation)
        {
            if (anchor == null || anchor.Length > MaximumExcerpt || rows.Count - cursor > MaximumRows)
                return null;

            var expected = anchor.Trim();

            if (expected.Length == 0)
                return null;

            var characters = 0L;
            int? found = null;

            for (var index = cursor; index < rows.Count; index++)
            {
                cancellation.ThrowIfCancellationRequested();

                var source = rows[index].Text;
                characters += source.Length + expected.Length;

                if (characters > MaximumCharacters)
                    return null;
                if (source.IndexOf(expected, StringComparison.Ordinal) < 0)
                    continue;
                if (source.Trim() == expected || found.HasValue)
                    return null;

                found = index;
            }

            // Only a completed unique-containing-line search justifies quoting a correction.
            return found;
        }

        private static string Quote(string value)
            => JsonSerializer.Serialize(value, new JsonSerializerOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
    }
}
