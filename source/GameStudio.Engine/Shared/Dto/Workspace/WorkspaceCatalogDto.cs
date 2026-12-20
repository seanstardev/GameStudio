using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class WorkspaceCatalogDto
    {
        public IReadOnlyList<WorkspaceEntryDto> Projects { get; }
        public IReadOnlyList<WorkspaceEntryDto> OtherEntries { get; }

        internal WorkspaceCatalogDto(IEnumerable<WorkspaceEntryDto> entries)
        {
            if (entries == null)
                throw new ArgumentNullException(nameof(entries));

            var copy = entries.ToArray();

            if (copy.Any(entry => entry == null))
                throw new ArgumentException(
                    "Workspace entries cannot contain null.", nameof(entries));

            var collisions = new HashSet<string>(copy.GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1).Select(group => group.Key), StringComparer.OrdinalIgnoreCase);

            var classified = copy.Select(entry => collisions.Contains(entry.Name)
                ? new WorkspaceEntryDto(entry.Name, WorkspaceEntryKindEnum.AmbiguousName, entry.GameBytes, entry.CreatedAt, entry.ModifiedAt)
                : entry).ToArray();

            Projects = Array.AsReadOnly(classified.Where(entry => entry.Kind == WorkspaceEntryKindEnum.Project).ToArray());
            OtherEntries = Array.AsReadOnly(classified.Where(entry => entry.Kind != WorkspaceEntryKindEnum.Project).ToArray());
        }
    }
}
