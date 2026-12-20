using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GameStudio.History
{
    /// <summary>Locates change records and derives the history state from the journal folders.</summary>
    internal static class FolderHistory
    {
        internal static readonly string[] Directories = { "state/applied", "state/redo" };

        internal static string Find(IHistoryLease lease, string id)
        {
            HistoryIdentity.Identifier(id, nameof(id));
            string? found = null;

            foreach (var directory in Directories)
            {
                var path = directory + "/" + id + ".xml";
                using var input = lease.OpenRead(path);
                if (input == null)
                    continue;
                if (found != null)
                    throw new InvalidDataException("Duplicate history identity across folders: " + id);

                found = path;
            }

            return found
                ?? HistoryPath.Change(id);
        }

        internal static byte[] State(IHistoryLease lease, bool ignoreRedo = false)
        {
            var baseHash = HistoryIdentity.Sha256(SessionXml.Required(lease, "state/base.html", HistoryLimits.ImageBytes));
            var records = ReadRecords(lease, ignoreRedo);

            return State(lease.GameId, baseHash, records);
        }

        internal static Dictionary<string, HistoryMetadataDto> ReadRecords(IHistoryLease lease, bool ignoreRedo = false)
        {
            var records = new Dictionary<string, HistoryMetadataDto>(StringComparer.Ordinal);
            var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var path in lease.ListChanges())
            {
                if (ignoreRedo && path.StartsWith("state/redo/", StringComparison.Ordinal))
                    continue;

                using var input = lease.OpenRead(path)
                    ?? throw new IOException(
                        "History disappeared while deriving folder state.");

                var row = HistoryXml.ReadMetadata(input);
                if (Path.GetFileName(path) != row.Id + ".xml" || row.GameId != lease.GameId || identities.Add(row.Id) == false)
                    throw new InvalidDataException("History filename, identity or game does not match: " + path);

                records.Add(path, row);
            }

            return records;
        }

        internal static byte[] State(string gameId, string baseHash, IReadOnlyDictionary<string, HistoryMetadataDto> records)
        {
            var rows = new Dictionary<string, HistoryMetadataDto>(StringComparer.Ordinal);
            var applied = new HashSet<string>(StringComparer.Ordinal);
            var redo = new HashSet<string>(StringComparer.Ordinal);

            foreach (var record in records)
            {
                var row = record.Value;
                rows.Add(row.Id, row);
                var directory = record.Key.Substring(0, record.Key.LastIndexOf('/'));

                if (directory == "state/applied" && row.State != "prepared")
                    applied.Add(row.Id);
                else if (directory == "state/redo")
                    redo.Add(row.Id);
            }

            var cursor = Extend(rows, applied, null);
            var tip = Extend(rows, redo, cursor);
            var chainCount = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (var id = tip; id != null; id = rows[id].ParentId)
            {
                if (seen.Add(id) == false || rows.ContainsKey(id) == false)
                    throw new InvalidDataException(
                        "Folder history contains a missing parent or cycle.");

                chainCount++;
            }

            return SessionXml.State(new WorkspaceStateDto(gameId, baseHash, tip, cursor, chainCount));
        }

        private static string? Extend(Dictionary<string, HistoryMetadataDto> rows, HashSet<string> remaining, string? parent)
        {
            var children = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var id in remaining)
            {
                var key = rows[id].ParentId
                    ?? string.Empty;

                if (children.ContainsKey(key))
                    throw new InvalidDataException(
                        "Folder history contains multiple continuations.");

                children.Add(key, id);
            }

            while (children.Count > 0)
            {
                var key = parent
                    ?? string.Empty;

                if (children.TryGetValue(key, out var child) == false)
                    throw new InvalidDataException(
                        "Folder history is disconnected.");

                children.Remove(key);
                parent = child;
            }

            return parent;
        }
    }
}
