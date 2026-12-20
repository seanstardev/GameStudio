using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace GameStudio.App
{
    internal sealed class WrapperThemeDto
    {
        public WrapperThemeDto(string name, long version, IReadOnlyDictionary<string, string> colours)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(colours);
            if (version < 0)
                throw new ArgumentOutOfRangeException(nameof(version));

            Name = name;
            Version = version;

            Colours = new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(colours, StringComparer.Ordinal));
        }

        public string Name { get; }
        public long Version { get; }
        public IReadOnlyDictionary<string, string> Colours { get; }
    }
}
