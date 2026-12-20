using System;

namespace GameStudio.Engine
{
    public sealed class WorkspaceEntryDto
    {
        public string Name { get; }
        public WorkspaceEntryKindEnum Kind { get; }
        public long? GameBytes { get; }
        public DateTimeOffset? CreatedAt { get; }
        public DateTimeOffset? ModifiedAt { get; }

        public WorkspaceEntryDto(string name, WorkspaceEntryKindEnum kind, long? gameBytes = null,
            DateTimeOffset? createdAt = null, DateTimeOffset? modifiedAt = null)
        {
            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            if (Enum.IsDefined(typeof(WorkspaceEntryKindEnum), kind) == false)
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (gameBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(gameBytes));

            Kind = kind;
            GameBytes = gameBytes;
            CreatedAt = createdAt;
            ModifiedAt = modifiedAt;
        }
    }
}
