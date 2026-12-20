using System;
using System.Collections.Generic;
using System.IO;

namespace GameStudio.History
{
    /// <summary>Builds an ordered history snapshot and locates its current cursor.</summary>
    internal static class HistoryIndex
    {
        internal static HistorySnapshotDto Read(IHistoryLease lease, byte[]? specifiedState = null, bool validateStatuses = true,
            IReadOnlyDictionary<string, HistoryMetadataDto>? capturedRecords = null, string? capturedBaseHash = null)
        {
            // One coherent metadata capture per index read. Repeated planning uses these owned immutable rows.
            var baseHash = capturedBaseHash
                ?? HistoryIdentity.Sha256(SessionXml.Required(lease, "state/base.html", HistoryLimits.ImageBytes));

            var records = capturedRecords
                ?? FolderHistory.ReadRecords(lease);

            var stateBytes = specifiedState
                ?? FolderHistory.State(lease.GameId, baseHash, records);

            var state = SessionXml.State(stateBytes);

            if (state.GameId != lease.GameId || state.BaseSha256 != baseHash)
                throw new InvalidDataException(
                    "Original history baseline does not match the verified image identity.");

            var rows = new Dictionary<string, HistoryMetadataDto>(StringComparer.OrdinalIgnoreCase);

            foreach (var record in records)
            {
                var metadata = record.Value;
                rows.Add(metadata.Id, metadata);
            }

            var chain = new List<HistoryMetadataDto>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var current = state.TipId;

            while (current != null)
            {
                if (seen.Add(current) == false || rows.TryGetValue(current, out var metadata) == false)
                    throw new InvalidDataException(
                        "History chain is cyclic or incomplete.");

                chain.Add(metadata);
                current = metadata.ParentId;
            }

            chain.Reverse();
            var hash = state.BaseSha256;
            var cursor = -1;

            for (var index = 0; index < chain.Count; index++)
            {
                var item = chain[index];

                if (item.Before.Sha256 != hash)
                    throw new InvalidDataException(
                        "History image chain is discontinuous.");

                hash = item.After.Sha256;

                if (item.Id == state.CursorId)
                    cursor = index;
            }

            if (state.CursorId != null && cursor < 0)
                throw new InvalidDataException(
                    "History cursor is outside the active chain.");

            for (var index = 0; index < chain.Count; index++)
            {
                var expected = index <= cursor
                    ? "applied"
                    : "undone";

                if (validateStatuses && chain[index].State != expected)
                    throw new InvalidDataException(
                        "History status conflicts with its cursor.");
            }

            return new HistorySnapshotDto(state, stateBytes, chain, cursor, records);
        }
    }
}
