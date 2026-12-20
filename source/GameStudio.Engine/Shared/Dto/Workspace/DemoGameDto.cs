using System;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class DemoGameDto
    {
        private readonly byte[]? _preview;
        public string Name { get; }
        public string Hash { get; }
        public long Bytes { get; }
        public DateTime CreatedAt { get; }
        public DateTime ModifiedAt { get; }

        public DemoGameDto(string name, string hash, long bytes, DateTime createdAt, DateTime modifiedAt, byte[]? preview)
        {
            ProjectNamePolicy.Validate(name);
            Name = name;

            Hash = hash
                ?? throw new ArgumentNullException(nameof(hash));

            Bytes = bytes;
            CreatedAt = createdAt;
            ModifiedAt = modifiedAt;
            _preview = preview?.ToArray();
        }

        public byte[]? CopyPreview()
            => _preview?.ToArray();
    }
}
