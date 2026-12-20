using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace GameStudio.History
{
    // Portable storage consumer. Production supplies the engine's existing writer/admission boundary.
    /// <summary>Coordinates history reads, commits and recovery through the storage lease.</summary>
    public sealed class HistorySession
    {
        private readonly IHistoryStorage _storage;
        private readonly HistoryWorkingSet? _workingSet;

        public HistorySession(IHistoryStorage storage, HistoryWorkingSet? workingSet = null)
        {
            _workingSet = workingSet;

            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));
        }

        public void Initialize(string gameId, CancellationToken cancellation = default)
        {
            HistoryIdentity.Identifier(gameId, nameof(gameId));
            using var lease = _storage.Acquire(cancellation);

            if (lease.ListChanges().Count != 0)
                throw new InvalidOperationException(
                    "History workspace is already initialized or contains records.");

            EnsureNoPending(lease);
            var game = SessionXml.Required(lease, "game.html", HistoryLimits.ImageBytes);
            cancellation.ThrowIfCancellationRequested();
            _workingSet?.Invalidate();
            HistoryBaseline.Create(lease, gameId, game);
        }

        public IReadOnlyList<HistoryMetadataDto> List(CancellationToken cancellation = default)
            => ReadOverview(cancellation).Entries;

        public HistoryOverviewDto ReadOverview(CancellationToken cancellation = default)
        {
            using var lease = _storage.Acquire(cancellation);
            EnsureNoPending(lease);
            var warm = _workingSet?.Snapshot != null;
            var snapshot = Current(lease);

            if (warm && HistoryIdentity.Sha256(SessionXml.Required(lease, "state/base.html", HistoryLimits.ImageBytes)) != snapshot.State.BaseSha256)
                throw new InvalidDataException(
                    "History baseline changed since opening this project.");

            return new HistoryOverviewDto(snapshot);
        }

        public HistoryImagesDto ReadImages(string id, CancellationToken cancellation = default)
        {
            HistoryIdentity.Identifier(id, nameof(id));
            using var lease = _storage.Acquire(cancellation);
            EnsureNoPending(lease);

            return HistoryReconstruction.Read(lease, HistoryIndex.Read(lease), id, cancellation);
        }

        public HistoryImagesDto ReadImagesFromBaseline(string id, CancellationToken cancellation = default)
        {
            HistoryIdentity.Identifier(id, nameof(id));
            using var lease = _storage.Acquire(cancellation);
            EnsureNoPending(lease);

            return HistoryReconstruction.Read(lease, HistoryIndex.Read(lease), id, cancellation, true);
        }

        // External changes require a read-only cursor. Normal Redo cleanup requires a matching live image.
        public HistoryPositionDto ReadRecoveryPosition(CancellationToken cancellation = default)
        {
            using var lease = _storage.Acquire(cancellation);
            using var pending = lease.OpenRead("state/transition.xml");
            if (pending != null)
                throw new InvalidOperationException("Finish pending History recovery first.");

            return new HistoryPositionDto(HistoryIndex.Read(lease));
        }

        public HistoryPositionDto ReadPosition(CancellationToken cancellation = default)
            => ReadOverview(cancellation).Position;

        public HistoryChangeDto ReadChange(string id, CancellationToken cancellation = default)
        {
            HistoryIdentity.Identifier(id, nameof(id));
            using var lease = _storage.Acquire(cancellation);
            var bytes = SessionXml.Required(lease, FolderHistory.Find(lease, id));
            using var input = new MemoryStream(bytes, false);

            var record = HistoryXml.Read(input);
            var state = Current(lease).State;

            if (record.Metadata.Id != id || record.Metadata.GameId != state.GameId)
                throw new InvalidDataException(
                    "Requested history identity does not match the workspace.");

            return record;
        }

        public bool Commit(HistoryChangeDto change, DateTimeOffset time, CancellationToken cancellation = default)
            => CommitCore(change, time, true, cancellation);

        // Durable preparation only. The owner must retain admission until Recover completes.
        public bool StageCommit(HistoryChangeDto change, DateTimeOffset time, CancellationToken cancellation = default)
            => CommitCore(change, time, false, cancellation);

        public HistoryCommitPlan PrepareCommit(CancellationToken cancellation = default)
        {
            var lease = _storage.Acquire(cancellation);

            try
            {
                EnsureNoPending(lease);

                return new HistoryCommitPlan(lease, Current(lease), _workingSet);
            }
            catch
            {
                lease.Dispose();

                throw;
            }
        }

        public int UndoThrough(string id, DateTimeOffset time, CancellationToken cancellation = default)
            => MoveThrough(id, time, true, cancellation);

        public int RedoThrough(string id, DateTimeOffset time, CancellationToken cancellation = default)
            => MoveThrough(id, time, false, cancellation);

        // Read-only confirmation after an IO error. Pending cleanup may remain, but no state is repaired here.
        public bool ConfirmTransition(string id, string operation, CancellationToken cancellation = default)
        {
            HistoryIdentity.Identifier(id, nameof(id));

            if (operation != "commit" && operation != "undo" && operation != "redo")
                throw new ArgumentException(
                    "Invalid history operation.", nameof(operation));

            using var lease = _storage.Acquire(cancellation);
            var snapshot = HistoryIndex.Read(lease);
            var bytes = SessionXml.Required(lease, FolderHistory.Find(lease, id));
            using var input = new MemoryStream(bytes, false);
            var record = HistoryXml.Read(input);
            var undo = operation == "undo";

            var cursor = undo
                ? record.Metadata.ParentId
                : id;

            if (record.Metadata.Id != id || record.Metadata.GameId != snapshot.State.GameId
                || snapshot.State.CursorId != cursor || (operation == "commit" && snapshot.State.TipId != id)
                || record.Metadata.State != (undo
                    ? "undone"
                    : "applied"))
                return false;

            using var pendingInput = lease.OpenRead("state/transition.xml");

            if (pendingInput != null)
            {
                using var pendingBytes = new LimitedMemoryStream(HistoryLimits.MetadataBytes);
                pendingInput.CopyTo(pendingBytes);
                var pendingRaw = pendingBytes.ToArray();
                if (HistoryTransaction.Supports(SessionXml.Read(pendingRaw).Name))
                    return FolderTransaction.Confirm(lease, id, operation);

                return false;
            }

            var image = SessionXml.Required(lease, "game.html", HistoryLimits.ImageBytes);

            var expected = undo
                ? record.Metadata.Before
                : record.Metadata.After;

            HistoryIdentity.Verify(image, expected.Bytes, expected.Sha256);

            if (undo)
                record.RedoGame(image);
            else
                record.UndoGame(image);

            return true;
        }

        public bool Recover(CancellationToken cancellation = default)
        {
            using var lease = _storage.Acquire(cancellation);
            cancellation.ThrowIfCancellationRequested();

            _workingSet?.Invalidate();
            var recovered = HistoryTransaction.Recover(lease);
            RedoCleanup.Run(lease);

            return recovered;
        }

        private bool CommitCore(HistoryChangeDto change, DateTimeOffset time, bool complete, CancellationToken cancellation)
        {
            if (change == null)
                throw new ArgumentNullException(nameof(change));

            using var lease = _storage.Acquire(cancellation);
            EnsureNoPending(lease);
            var snapshot = Current(lease);
            var game = SessionXml.Required(lease, "game.html", HistoryLimits.ImageBytes);

            if (HistoryIdentity.Sha256(game) != snapshot.CurrentSha256)
                throw new InvalidDataException(
                    "Authoritative game does not match the selected history position.");

            var metadata = change.Metadata;
            var path = FolderHistory.Find(lease, metadata.Id);
            using var previousInput = lease.OpenRead(path);
            byte[]? previous = null;

            if (previousInput != null)
            {
                using var output = new LimitedMemoryStream(HistoryLimits.XmlBytes);
                previousInput.CopyTo(output);
                previous = output.ToArray();
                previousInput.Dispose();
                using var input = new MemoryStream(previous, false);
                var old = HistoryXml.Read(input);

                if (old.Metadata.Id != metadata.Id || old.Metadata.Before.Sha256 != metadata.Before.Sha256 || old.Metadata.After.Sha256 != metadata.After.Sha256
                    || old.Metadata.GameId != metadata.GameId
                    || HistoryIdentity.Sha256(old.CopyOriginalPatch()) != HistoryIdentity.Sha256(change.CopyOriginalPatch()))
                    throw new InvalidDataException(
                        "History ID has already been used for different content.");

                if (old.Metadata.State != "prepared")
                    return false;
            }

            if (metadata.State != "prepared" || metadata.GameId != snapshot.State.GameId
                || metadata.ParentId != snapshot.State.CursorId || metadata.Before.Sha256 != snapshot.CurrentSha256)
                throw new InvalidDataException(
                    "Prepared change does not match the active game/history position.");

            var after = change.RedoGame(game);
            change.UndoGame(after);
            var bytes = HistoryXml.Write(change);
            cancellation.ThrowIfCancellationRequested();

            var sources = HistoryWorkingSet.CommitSources(lease, snapshot);
            _workingSet?.Invalidate();
            if (previous == null)
                lease.Replace(path, bytes, null);
            else if (HistoryIdentity.Sha256(previous) != HistoryIdentity.Sha256(bytes))
                throw new InvalidDataException(
                    "Orphaned prepared record differs from the retried change.");

            var next = new WorkspaceStateDto(
                snapshot.State.GameId, snapshot.State.BaseSha256, metadata.Id, metadata.Id, checked(snapshot.State.Revision + 1));

            sources[path] = bytes;
            var proof = FolderTransaction.Publish(lease, next, change, "commit", time, bytes, complete, snapshot.Records, sources);
            if (complete && _workingSet != null)
                _workingSet.Snapshot = proof.Snapshot;

            return true;
        }

        private int MoveThrough(string id, DateTimeOffset time, bool undo, CancellationToken cancellation)
        {
            HistoryIdentity.Identifier(id, nameof(id));
            using var lease = _storage.Acquire(cancellation);
            EnsureNoPending(lease);
            var snapshot = Current(lease);
            var target = snapshot.Chain.ToList().FindIndex(row => row.Id == id);

            if (target < 0 || (undo && target > snapshot.CursorIndex) || (undo == false && target <= snapshot.CursorIndex))
                throw new InvalidOperationException(
                    "Requested history range is not eligible.");

            var start = undo
                ? snapshot.CursorIndex
                : snapshot.CursorIndex + 1;

            var step = undo
                ? -1
                : 1;

            var rows = new List<HistoryChangeDto>();
            var image = SessionXml.Required(lease, "game.html", HistoryLimits.ImageBytes);

            // Preflight the entire range under the same lease before any publication.
            for (var index = start; ; index += step)
            {
                var metadata = snapshot.Chain[index];
                var bytes = SessionXml.Required(lease, FolderHistory.Find(lease, metadata.Id));
                using var input = new MemoryStream(bytes, false);
                var record = HistoryXml.Read(input);

                HistoryWorkingSet.Check(metadata, record.Metadata);

                image = undo
                    ? record.UndoGame(image)
                    : record.RedoGame(image);

                rows.Add(record);
                cancellation.ThrowIfCancellationRequested();

                if (index == target)
                    break;
            }

            foreach (var record in rows)
            {
                cancellation.ThrowIfCancellationRequested();
                var state = snapshot.State;

                var cursor = undo
                    ? record.Metadata.ParentId
                    : record.Metadata.Id;

                var next = new WorkspaceStateDto(state.GameId, state.BaseSha256, state.TipId, cursor, checked(state.Revision + 1));
                var path = FolderHistory.Find(lease, record.Metadata.Id);
                if (snapshot.Records.ContainsKey(path) == false)
                    throw new InvalidDataException(
                        "Selected history record moved before publication.");

                var currentRecord = SessionXml.Required(lease, path);
                var sources = new Dictionary<string, byte[]>(StringComparer.Ordinal) { [path] = currentRecord };

                var operation = undo
                    ? "undo"
                    : "redo";

                _workingSet?.Invalidate();
                var proof = FolderTransaction.Publish(lease, next, record, operation, time, currentRecord, true, snapshot.Records, sources);
                snapshot = proof.Snapshot;
                if (_workingSet != null)
                    _workingSet.Snapshot = snapshot;
            }

            return rows.Count;
        }

        private HistorySnapshotDto Current(IHistoryLease lease)
        {
            var snapshot = _workingSet?.Snapshot;
            if (snapshot != null)
            {
                if (snapshot.State.GameId != lease.GameId)
                    throw new InvalidOperationException(
                        "A History working set belongs to a single project.");

                return snapshot;
            }

            snapshot = HistoryIndex.Read(lease);
            if (_workingSet != null)
                _workingSet.Snapshot = snapshot;

            return snapshot;
        }

        private void EnsureNoPending(IHistoryLease lease)
        {
            using var pending = lease.OpenRead("state/transition.xml");

            if (pending != null)
                throw new InvalidOperationException(
                    "History recovery must finish before a new operation.");

            if (_workingSet?.Snapshot == null)
                RedoCleanup.Run(lease);
        }
    }
}
