using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace GameStudio.App
{
    internal sealed record PatchFileDto
    {
        public string Path { get; }
        public ReadOnlyCollection<PatchLineDto> Lines { get; }

        public PatchFileDto(string path, IEnumerable<PatchLineDto> lines)
        {
            ArgumentNullException.ThrowIfNull(path);
            ArgumentNullException.ThrowIfNull(lines);
            Path = path;
            Lines = new List<PatchLineDto>(lines).AsReadOnly();
        }
    }
}
