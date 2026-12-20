using System;

namespace GameStudio.Content
{
    internal sealed class ContentFileDto
    {
        public string Path { get; }
        public string Resource { get; }
        public string Hash { get; }

        public ContentFileDto(string path, string resource, string hash)
        {
            Path = path
                ?? throw new ArgumentNullException(nameof(path));

            Resource = resource
                ?? throw new ArgumentNullException(nameof(resource));

            Hash = hash
                ?? throw new ArgumentNullException(nameof(hash));
        }
    }
}
