using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace GameStudio.History
{
    internal sealed class HistorySnapshotDto
    {
        internal WorkspaceStateDto State { get; }
        internal byte[] StateBytes { get; }
        internal IReadOnlyList<HistoryMetadataDto> Chain { get; }
        internal IReadOnlyDictionary<string, HistoryMetadataDto> Records { get; }
        internal int CursorIndex { get; }
        internal string CurrentSha256
            => CursorIndex < 0
                ? State.BaseSha256
                : Chain[CursorIndex].After.Sha256;

        internal HistorySnapshotDto(WorkspaceStateDto state, byte[] stateBytes, IEnumerable<HistoryMetadataDto> chain,
            int cursorIndex, IReadOnlyDictionary<string, HistoryMetadataDto> records)
        {
            State = state
                ?? throw new ArgumentNullException(nameof(state));

            StateBytes = stateBytes.ToArray();
            Chain = Array.AsReadOnly(chain.ToArray());
            Records = new ReadOnlyDictionary<string, HistoryMetadataDto>(records.ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal));
            CursorIndex = cursorIndex;
        }
    }
}
