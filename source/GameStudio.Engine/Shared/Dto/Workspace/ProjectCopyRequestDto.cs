using System;

namespace GameStudio.Engine
{
    public sealed class ProjectCopyRequestDto
    {
        public ProjectCopySourceDto Source { get; }
        public string Name { get; }
        public bool IncludeSavedProgress { get; }

        public ProjectCopyRequestDto(ProjectCopySourceDto source, string name, bool includeSavedProgress)
        {
            Source = source
                ?? throw new ArgumentNullException(nameof(source));

            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            IncludeSavedProgress = includeSavedProgress;
        }
    }
}
