using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace GameStudio.History
{
    /// <summary>Reconstructs the images for a requested change from the available history chain.</summary>
    internal static class HistoryReconstruction
    {
        internal static HistoryImagesDto Read(IHistoryLease lease, HistorySnapshotDto current, string id, CancellationToken cancellation, bool useBaseline = false)
        {
            var targetState = new WorkspaceStateDto(current.State.GameId, current.State.BaseSha256, id, id, current.State.Revision);
            var target = HistoryIndex.Read(lease, SessionXml.State(targetState), false);

            // Recovery can start at the baseline even when the current game image is unavailable.
            var sourcePath = useBaseline
                ? Array.Empty<HistoryMetadataDto>()
                : current.Chain.Take(current.CursorIndex + 1).ToArray();

            var targetPath = target.Chain.ToArray();
            var common = 0;

            while (common < sourcePath.Length && common < targetPath.Length && sourcePath[common].Id == targetPath[common].Id)
                common++;

            var image = useBaseline
                ? HistoryBaseline.Read(lease, current.State)
                : SessionXml.Required(lease, "game.html", HistoryLimits.ImageBytes);

            var expected = useBaseline
                ? current.State.BaseSha256
                : current.CurrentSha256;

            if (HistoryIdentity.Sha256(image) != expected)
                throw new InvalidDataException(
                    "Cannot reconstruct history from an unexpected working game.");

            foreach (var item in sourcePath.Skip(common).Reverse())
            {
                cancellation.ThrowIfCancellationRequested();
                image = Change(lease, item.Id).UndoGame(image);
            }

            foreach (var item in targetPath.Skip(common))
            {
                cancellation.ThrowIfCancellationRequested();
                image = Change(lease, item.Id).RedoGame(image);
            }

            var record = Change(lease, id);
            var before = record.UndoGame(image);
            record.RedoGame(before);

            return new HistoryImagesDto(before, image);
        }

        private static HistoryChangeDto Change(IHistoryLease lease, string id)
        {
            var bytes = SessionXml.Required(lease, FolderHistory.Find(lease, id));
            using var input = new MemoryStream(bytes, false);
            var change = HistoryXml.Read(input);

            if (change.Metadata.Id != id)
                throw new InvalidDataException(
                    "Historical record identity changed.");

            return change;
        }
    }
}
