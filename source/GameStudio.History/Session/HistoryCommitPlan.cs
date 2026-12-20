using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace GameStudio.History
{
    // Owns the borrowed History lease through durable acceptance and publication.
    /// <summary>Holds the lease and source images needed to stage and publish a single history change.</summary>
    public sealed class HistoryCommitPlan : IDisposable
    {
        private readonly IHistoryLease _lease;
        private readonly HistoryWorkingSet? _workingSet;
        private readonly Dictionary<string, byte[]> _records;
        private readonly byte[] _base;
        private readonly byte[] _before;
        private readonly HistorySnapshotDto _snapshot;
        private FolderPublicationProofDto? _publication;
        private bool _disposed;
        private bool _started;

        public HistoryOverviewDto Overview { get; }

        internal HistoryCommitPlan(IHistoryLease lease, HistorySnapshotDto snapshot, HistoryWorkingSet? workingSet)
        {
            _lease = lease
                ?? throw new ArgumentNullException(nameof(lease));

            _workingSet = workingSet;

            _snapshot = snapshot
                ?? throw new ArgumentNullException(nameof(snapshot));

            _records = HistoryWorkingSet.CommitSources(lease, snapshot);
            _base = SessionXml.Required(lease, "state/base.html", HistoryLimits.ImageBytes);
            _before = SessionXml.Required(lease, "game.html", HistoryLimits.ImageBytes);

            if (HistoryIdentity.Sha256(_base) != snapshot.State.BaseSha256)
                throw new InvalidDataException(
                    "History baseline changed after opening this project.");

            Overview = new HistoryOverviewDto(_snapshot);

            if (HistoryIdentity.Sha256(_before) != _snapshot.CurrentSha256)
                throw new InvalidDataException(
                    "Authoritative game does not match the selected history position.");
        }

        public HistoryChangeDto ReadChange(string id)
        {
            Active();
            HistoryIdentity.Identifier(id, nameof(id));
            var path = _records.Keys.SingleOrDefault(path => Path.GetFileNameWithoutExtension(path) == id);

            if (path == null)
                throw new FileNotFoundException(
                    "History record is outside this save plan.", id);

            using var input = new MemoryStream(_records[path], false);

            return HistoryXml.Read(input);
        }

        /// <summary>Stages the change for publication by a caller coordinating a larger write.</summary>
        public void Stage(HistoryChangeDto change, DateTimeOffset time, CancellationToken cancellation = default)
            => Publish(change, time, cancellation, false);

        /// <summary>Stages and completes the change as one history operation.</summary>
        public void Commit(HistoryChangeDto change, DateTimeOffset time, CancellationToken cancellation = default)
            => Publish(change, time, cancellation, true);

        private void Publish(HistoryChangeDto change, DateTimeOffset time, CancellationToken cancellation, bool complete)
        {
            Active();

            if (change == null)
                throw new ArgumentNullException(nameof(change));
            if (_started)
                throw new InvalidOperationException(
                    "This History save plan has already been used.");

            var metadata = change.Metadata;

            var previous = _snapshot.Records.SingleOrDefault(row =>
                string.Equals(row.Value.Id, metadata.Id, StringComparison.OrdinalIgnoreCase));

            if (metadata.State != "prepared" || metadata.GameId != _snapshot.State.GameId
                || metadata.ParentId != _snapshot.State.CursorId || metadata.Before.Sha256 != _snapshot.CurrentSha256
                || (previous.Key != null && (previous.Value.State != "prepared" || previous.Key != HistoryPath.Change(metadata.Id))))
                throw new InvalidDataException(
                    "Prepared change does not match its admitted History save plan.");

            // Exact disk witnesses invalidate the plan even when timestamps and sizes are unchanged.
            VerifySources();
            var after = change.RedoGame(_before);
            change.UndoGame(after);
            var bytes = HistoryXml.Write(change);

            if (previous.Key != null && bytes.SequenceEqual(_records[previous.Key]) == false)
                throw new InvalidDataException(
                    "Orphaned prepared record differs from the retried save plan.");

            cancellation.ThrowIfCancellationRequested();
            _started = true;
            _workingSet?.Invalidate();
            var path = HistoryPath.Change(metadata.Id);

            if (previous.Key == null)
                _lease.Replace(path, bytes, null);

            var next = new WorkspaceStateDto(_snapshot.State.GameId, _snapshot.State.BaseSha256,
                metadata.Id, metadata.Id, checked(_snapshot.State.Revision + 1));

            var payloads = _records.ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            payloads[path] = bytes;
            var proof = FolderTransaction.Publish(_lease, next, change, "commit", time, bytes, complete, _snapshot.Records, payloads);
            if (complete == false)
                _publication = proof;
            else if (_workingSet != null)
                _workingSet.Snapshot = proof.Snapshot;
        }

        /// <summary>Finishes publication of the staged change.</summary>
        public void Complete()
        {
            Active();

            if (_publication == null)
                throw new InvalidOperationException(
                    "History save preparation has not completed.");

            FolderTransaction.Recover(_lease, proof: _publication);
            if (_workingSet != null)
                _workingSet.Snapshot = _publication.Snapshot;

            _publication = null;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _lease.Dispose();
        }

        private void VerifySources()
        {
            using var pending = _lease.OpenRead("state/transition.xml");
            var buffer = new byte[81920];

            if (pending != null
                || _records.Any(row => !SessionXml.Matches(_lease, row.Key, row.Value, buffer))
                || !SessionXml.Matches(_lease, "state/base.html", _base, buffer)
                || !SessionXml.Matches(_lease, "game.html", _before, buffer))
                throw new InvalidDataException(
                    "Game or History changed after save planning; nothing was admitted.");
        }

        private void Active()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(HistoryCommitPlan));
        }
    }
}
