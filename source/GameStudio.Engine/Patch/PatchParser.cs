using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using GameStudio.Core.Response;

namespace GameStudio.Engine
{
    /// <summary>Dispatches a marked response to the parser for its declared patch format.</summary>
    public static class PatchParser
    {
        public static ParsedPatchDto Parse(string body)
            => Parse(body, null);

        internal static ParsedPatchDto Parse(string body, ISet<string>? knownPaths)
        {
            if (body == null)
                throw new ArgumentNullException(nameof(body));

            if (AiderExplicitSyntax.LooksLike(body))
                return AiderExplicitParser.Parse(body);

            // Incoming formats remain accepted independently of outgoing preference.
            return V4aParser.LooksLike(body)
                ? V4aParser.Parse(body)
                : AiderParser.Parse(body, knownPaths);
        }

        public static string ResponseBody(string text)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));

            var normalized = PatchResponse.Normalize(text);

            if (normalized.StartsWith("GAMESTUDIO_DIFF_BEGIN", StringComparison.Ordinal) == false)
                return text;

            // A selected response body may already be unwrapped. Automatic discovery still requires its known UID.
            var first = Regex.Match(normalized, "^GAMESTUDIO_DIFF_BEGIN:([A-Za-z0-9_-]{1,96})\\n");

            if (first.Success)
            {
                var end = "GAMESTUDIO_DIFF_END:" + first.Groups[1].Value;
                var at = normalized.LastIndexOf("\n" + end, StringComparison.Ordinal);

                if (at >= first.Length && Regex.IsMatch(normalized.Substring(at + 1 + end.Length), "^\\n?$"))
                    return normalized.Substring(first.Length, at + 1 - first.Length);
            }

            throw PatchRules.Reject(
                "The patch file needs complete matching GAMESTUDIO_DIFF_BEGIN and GAMESTUDIO_DIFF_END lines.",
                code: "invalid-framing");
        }
    }
}
