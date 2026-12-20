using System;
using System.Collections.Generic;
using System.Linq;
using GameStudio.Core.Response;

namespace GameStudio.App
{
    /// <summary>Identifies clipboard content addressed to a pending patch request.</summary>
    internal static class DiffClipboardParser
    {
        public const int MaxTextCharacters = 4194304;
        public const int MaxCandidateCharacters = 2097152;

        public static IReadOnlyList<DiffClipboardMatchDto> Read(
            string text, IReadOnlyList<DiffClipboardRequestDto> requests, int generation)
        {
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(requests);
            if (requests.Any(item => item == null))
                throw new ArgumentException(
                    "Clipboard requests cannot contain null.", nameof(requests));

            if (text.Length > MaxTextCharacters || requests.Count == 0)
                return Array.Empty<DiffClipboardMatchDto>();

            var eligible = requests.GroupBy(item => item.DiffId, StringComparer.Ordinal)
                .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);

            var matches = new List<DiffClipboardMatchDto>();
            long characters = 0;
            foreach (var pair in eligible)
            {
                var marked = pair.Key.StartsWith("resource-", StringComparison.Ordinal)
                    ? ResourceResponse.Marked(text, pair.Key)
                    : PatchResponse.Marked(text, pair.Key);

                var patches = marked
                    .Where(patch => pair.Value.Prompt.Contains(patch, StringComparison.Ordinal) == false).ToArray();

                if (patches.Length == 0)
                    continue;
                if (patches.Length > 16 || patches.Any(patch => patch.Length > MaxCandidateCharacters))
                    return Array.Empty<DiffClipboardMatchDto>();

                characters += patches.Sum(patch => (long)patch.Length);
                if (characters > MaxTextCharacters)
                    return Array.Empty<DiffClipboardMatchDto>();

                matches.Add(new DiffClipboardMatchDto(generation, pair.Key, patches));
            }

            return matches.AsReadOnly();
        }
    }
}
