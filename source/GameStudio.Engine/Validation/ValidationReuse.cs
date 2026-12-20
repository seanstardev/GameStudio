using System.Collections.Generic;

namespace GameStudio.Engine
{
    // Engine-owned, bounded process-local receipts. No persisted flag or timestamp is validation authority.
    /// <summary>Owns the reusable validation caches and exposes their diagnostic snapshots.</summary>
    internal static class ValidationReuse
    {
        internal static readonly ValidationCache<VerifiedTextDto<GameContainerDto>> Containers = new("containers", 32, 64L * 1024 * 1024);
        internal static readonly ValidationCache<VerifiedTextDto<string>> Rebuilds = new("rebuilds", 16, 32L * 1024 * 1024);
        internal static readonly ValidationCache<ModuleProjectValidationDto> Projects = new("projects", 16, 32L * 1024 * 1024);

        internal static readonly ValidationCache<VerifiedTextDto<IReadOnlyList<GameRecordDto>>> DataRecords = new("data-records", 16, 16L * 1024 * 1024);

        internal static ValidationCacheSnapshotDto[] Snapshot()
            => new[]
            {
                Containers.Snapshot(),
                DataRecords.Snapshot(),
                Rebuilds.Snapshot(),
                Projects.Snapshot()
            };

        internal static void Clear()
        {
            Containers.Clear();
            DataRecords.Clear();
            Rebuilds.Clear();
            Projects.Clear();
        }
    }
}
