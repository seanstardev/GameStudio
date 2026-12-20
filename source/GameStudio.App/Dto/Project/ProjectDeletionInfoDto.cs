using System;

namespace GameStudio.App
{
    /// <summary>Carries the details of a proposed removal from review to the deletion operation.</summary>
    internal sealed class ProjectDeletionInfoDto
    {
        public string Name { get; }
        public string SourceHash { get; }
        public int CheckpointCount { get; }
        public bool HasHistory { get; }
        public bool HasSavedProgress { get; }
        public bool HasResources { get; }
        public bool HasPrompts { get; }

        public ProjectDeletionInfoDto(string name, string sourceHash, int checkpointCount, bool hasHistory, bool hasSavedProgress, bool hasResources, bool hasPrompts)
        {
            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            SourceHash = sourceHash
                ?? throw new ArgumentNullException(nameof(sourceHash));

            if (checkpointCount < 0)
                throw new ArgumentOutOfRangeException(nameof(checkpointCount));
            CheckpointCount = checkpointCount;
            HasHistory = hasHistory;
            HasSavedProgress = hasSavedProgress;
            HasResources = hasResources;
            HasPrompts = hasPrompts;
        }
    }
}
