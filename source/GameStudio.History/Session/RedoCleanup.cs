using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace GameStudio.History
{
    /// <summary>Removes abandoned redo records after the replacement branch has been accepted.</summary>
    internal static class RedoCleanup
    {
        internal static void Run(IHistoryLease lease)
        {
            var paths = lease.ListChanges().Where(path => path.StartsWith("state/redo/", StringComparison.Ordinal)).ToArray();
            if (paths.Length == 0)
                return;

            using var baseline = lease.OpenRead("state/base.html");
            if (baseline == null)
                return;

            var state = SessionXml.State(FolderHistory.State(lease, true));
            var image = SessionXml.Required(lease, "game.html", HistoryLimits.ImageBytes);
            var applied = HistoryIndex.Read(new PlannedHistoryLease(lease, WithoutRedo(lease)), SessionXml.State(state));
            if (HistoryIdentity.Sha256(image) != applied.CurrentSha256)
                throw new InvalidDataException(
                    "Redo cleanup refuses an unexpected working game.");

            var remaining = new Dictionary<string, HistoryMetadataDto>(StringComparer.Ordinal);
            foreach (var path in paths)
            {
                try
                {
                    using var input = lease.OpenRead(path)
                        ?? throw new IOException("Redo disappeared during inspection: " + path);

                    var row = HistoryXml.ReadMetadata(input);
                    if (Path.GetFileName(path) != row.Id + ".xml" || row.GameId != state.GameId || row.State != "undone")
                        throw new InvalidDataException(
                            "Redo identity does not match its folder.");

                    remaining.Add(path, row);
                }
                catch (Exception error) when (error is InvalidDataException || error is XmlException || error is ArgumentException || error is FormatException)
                {
                    Remove(lease, path);
                }
            }

            var parent = state.CursorId;
            while (remaining.Count != 0)
            {
                var candidates = remaining.Where(pair => pair.Value.ParentId == parent).ToArray();
                if (candidates.Length != 1)
                    break;

                var candidate = candidates[0];

                try
                {
                    using var input = lease.OpenRead(candidate.Key)
                        ?? throw new IOException("Redo disappeared during validation: " + candidate.Key);

                    var change = HistoryXml.Read(input);
                    var after = change.RedoGame(image);
                    change.UndoGame(after);
                    image = after;
                    parent = change.Metadata.Id;
                    remaining.Remove(candidate.Key);
                }
                catch (Exception error) when (error is InvalidDataException || error is XmlException || error is ArgumentException || error is FormatException)
                {
                    break;
                }
            }

            // Retain only the unambiguous, fully verified prefix. A damaged step invalidates its dependent suffix.
            foreach (var path in remaining.Keys)
                Remove(lease, path);
        }

        private static Dictionary<string, byte[]> WithoutRedo(IHistoryLease lease)
            => lease.ListChanges().Where(path => path.StartsWith("state/redo/", StringComparison.Ordinal) == false)
                .ToDictionary(path => path, path => SessionXml.Required(lease, path), StringComparer.Ordinal);

        private static void Remove(IHistoryLease lease, string path)
        {
            var bytes = SessionXml.Required(lease, path);
            lease.Delete(path, HistoryIdentity.Sha256(bytes));
        }
    }
}
