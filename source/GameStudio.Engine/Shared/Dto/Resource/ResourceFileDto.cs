using System;

namespace GameStudio.Engine
{
    public sealed class ResourceFileDto
    {
        public string Name { get; }
        public string Path { get; }
        public long Bytes { get; }
        public string MediaType { get; }

        internal ResourceFileDto(string name, string path, long bytes, string mediaType)
        {
            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            Path = path
                ?? throw new ArgumentNullException(nameof(path));

            MediaType = mediaType
                ?? throw new ArgumentNullException(nameof(mediaType));

            Bytes = bytes;
        }
    }
}
