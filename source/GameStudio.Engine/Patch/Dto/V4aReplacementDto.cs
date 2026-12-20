using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    internal sealed class V4aReplacementDto
    {
        internal int Start { get; }
        internal int Count { get; }
        internal IReadOnlyList<string> Lines { get; }

        internal V4aReplacementDto(int start, int count, IEnumerable<string> lines)
        {
            if (start < 0)
                throw new ArgumentOutOfRangeException(nameof(start));
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (lines == null)
                throw new ArgumentNullException(nameof(lines));

            Start = start;
            Count = count;
            Lines = Array.AsReadOnly(lines.ToArray());
        }
    }
}
