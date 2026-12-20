using System;
using System.Linq;

namespace GameStudio.App
{
    /// <summary>Describes a workspace game for the open-game list.</summary>
    internal sealed record ProjectInfoDto
    {
        public bool NeedsRecovery { get; init; }
        public string Name { get; }
        public DateTime CreatedAt { get; }
        public DateTime ModifiedAt { get; }
        public long Size { get; }
        public DateTime? PreviewModifiedAt { get; init; }
        private readonly byte[]? _preview;

        public byte[]? CopyPreview()
            => _preview?.ToArray();

        public ProjectInfoDto(string name, DateTime createdAt, DateTime modifiedAt, long size)
            : this(name, createdAt, modifiedAt, size, null)
        {
        }

        public ProjectInfoDto(string name, DateTime createdAt, DateTime modifiedAt, long size, byte[]? preview)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentOutOfRangeException.ThrowIfNegative(size);
            Name = name;
            CreatedAt = createdAt;
            ModifiedAt = modifiedAt;
            Size = size;
            _preview = preview?.ToArray();
        }
    }
}
