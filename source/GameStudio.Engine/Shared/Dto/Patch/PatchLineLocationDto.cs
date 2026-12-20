using System;

namespace GameStudio.Engine
{
    public sealed class PatchLineLocationDto
    {
        public int ResponseLine { get; }
        public int Column { get; }
        public int Element { get; }
        public string Encoded { get; }

        public PatchLineLocationDto(int responseLine, int column, int element, string encoded)
        {
            if (responseLine < 1)
                throw new ArgumentOutOfRangeException(nameof(responseLine));
            if (column < 1)
                throw new ArgumentOutOfRangeException(nameof(column));
            if (element < 1)
                throw new ArgumentOutOfRangeException(nameof(element));

            Encoded = encoded
                ?? throw new ArgumentNullException(nameof(encoded));

            ResponseLine = responseLine;
            Column = column;
            Element = element;
        }
    }
}
