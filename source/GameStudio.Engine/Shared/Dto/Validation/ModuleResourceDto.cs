using System;

namespace GameStudio.Engine
{
    public sealed class ModuleResourceDto
    {
        public string Path { get; }
        public string Source { get; }
        public string MediaType { get; }

        internal ModuleResourceDto(string path, string source, string mediaType)
        {
            Path = path
                ?? throw new ArgumentNullException(nameof(path));

            Source = source
                ?? throw new ArgumentNullException(nameof(source));

            MediaType = mediaType
                ?? throw new ArgumentNullException(nameof(mediaType));
        }
    }
}
