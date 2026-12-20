using System;

namespace GameStudio.Engine
{
    public sealed class ProjectCopySourceDto
    {
        public string Name { get; }
        public string SourceHash { get; }
        public string SuggestedName { get; }
        public bool HasSavedProgress { get; }

        internal ProjectCopySourceDto(string name, string sourceHash, string suggestedName, bool hasSavedProgress)
        {
            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            SourceHash = sourceHash
                ?? throw new ArgumentNullException(nameof(sourceHash));

            SuggestedName = suggestedName
                ?? throw new ArgumentNullException(nameof(suggestedName));

            HasSavedProgress = hasSavedProgress;
        }
    }
}
