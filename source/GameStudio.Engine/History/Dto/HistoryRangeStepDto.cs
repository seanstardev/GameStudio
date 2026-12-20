using System;

namespace GameStudio.Engine
{
    internal sealed class HistoryRangeStepDto
    {
        internal string Name { get; }
        internal string Fingerprint { get; }

        internal HistoryRangeStepDto(string name, string fingerprint)
        {
            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            Fingerprint = fingerprint
                ?? throw new ArgumentNullException(nameof(fingerprint));
        }
    }
}
