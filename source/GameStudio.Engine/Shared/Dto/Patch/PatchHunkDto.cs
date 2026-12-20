using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class PatchHunkDto
    {
        public IReadOnlyList<string> Search { get; }
        public IReadOnlyList<string> Replacement { get; }
        public string? Anchor { get; }
        public bool EndOfFile { get; }
        public int ResponseLine { get; }
        public IReadOnlyList<int> SearchResponseLines { get; }
        public IReadOnlyList<PatchContextLineDto> ContextLines { get; }
        public bool ExplicitEncoding { get; }
        public IReadOnlyList<PatchLineLocationDto> ExplicitSearchLocations { get; }
        public IReadOnlyList<PatchLineLocationDto> ExplicitReplacementLocations { get; }

        public PatchHunkDto(
            IEnumerable<string> search,
            IEnumerable<string> replacement,
            int responseLine,
            string? anchor = null,
            bool endOfFile = false,
            IEnumerable<int>? searchResponseLines = null)
            : this(search, replacement, responseLine, anchor, endOfFile, searchResponseLines, null, null, null)
        {
        }

        public PatchHunkDto(
            IEnumerable<string> search,
            IEnumerable<string> replacement,
            int responseLine,
            string? anchor,
            bool endOfFile,
            IEnumerable<int>? searchResponseLines,
            IEnumerable<PatchContextLineDto>? contextLines,
            IEnumerable<PatchLineLocationDto>? explicitSearchLocations = null,
            IEnumerable<PatchLineLocationDto>? explicitReplacementLocations = null)
        {
            if (search == null)
                throw new ArgumentNullException(nameof(search));
            if (replacement == null)
                throw new ArgumentNullException(nameof(replacement));

            var searchCopy = search.ToArray();
            var replacementCopy = replacement.ToArray();

            if (searchCopy.Any(line => line == null) || replacementCopy.Any(line => line == null))
                throw new ArgumentException(
                    "Patch lines cannot contain null.");
            if (responseLine < 1)
                throw new ArgumentOutOfRangeException(nameof(responseLine));

            Search = Array.AsReadOnly(searchCopy);
            Replacement = Array.AsReadOnly(replacementCopy);
            ResponseLine = responseLine;
            Anchor = anchor;
            EndOfFile = endOfFile;

            var responseLines = searchResponseLines?.ToArray()
                ?? Array.Empty<int>();

            if (responseLines.Length != 0 && (responseLines.Length != searchCopy.Length || responseLines.Any(line => line < 1)))
                throw new ArgumentException(
                    "Search response locations must match the source lines and be one-based.", nameof(searchResponseLines));
            SearchResponseLines = Array.AsReadOnly(responseLines);

            var contexts = contextLines?.ToArray()
                ?? Array.Empty<PatchContextLineDto>();

            var previousSearch = -1;
            var previousReplacement = -1;
            foreach (var context in contexts)
            {
                if (context == null || context.SearchIndex <= previousSearch || context.ReplacementIndex <= previousReplacement
                    || context.SearchIndex >= searchCopy.Length || context.ReplacementIndex >= replacementCopy.Length
                    || searchCopy[context.SearchIndex] != replacementCopy[context.ReplacementIndex])
                    throw new ArgumentException(
                        "Context locations must identify equal, source-ordered lines in both sides.", nameof(contextLines));

                previousSearch = context.SearchIndex;
                previousReplacement = context.ReplacementIndex;
            }
            ContextLines = Array.AsReadOnly(contexts);
            if ((explicitSearchLocations == null) != (explicitReplacementLocations == null))
                throw new ArgumentException(
                    "Both encoded sections must supply their source-line locations.");

            ExplicitEncoding = explicitSearchLocations != null;
            ExplicitSearchLocations = CopyLocations(explicitSearchLocations, searchCopy.Length);
            ExplicitReplacementLocations = CopyLocations(explicitReplacementLocations, replacementCopy.Length);
        }

        private static IReadOnlyList<PatchLineLocationDto> CopyLocations(IEnumerable<PatchLineLocationDto>? locations, int count)
        {
            var copy = locations?.ToArray()
                ?? Array.Empty<PatchLineLocationDto>();

            if (locations != null && (copy.Length != count || copy.Any(location => location == null)))
                throw new ArgumentException(
                    "Encoded line locations must identify every source-line element.", nameof(locations));

            return Array.AsReadOnly(copy);
        }
    }
}
