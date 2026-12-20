using System;

namespace GameStudio.Engine
{
    public sealed class PatchContextLineDto
    {
        public int SearchIndex { get; }
        public int ReplacementIndex { get; }

        public PatchContextLineDto(int searchIndex, int replacementIndex)
        {
            if (searchIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(searchIndex));
            if (replacementIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(replacementIndex));

            SearchIndex = searchIndex;
            ReplacementIndex = replacementIndex;
        }
    }
}
