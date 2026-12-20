using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using GameStudio.History;

namespace GameStudio.Engine
{
    // The session owner already holds the engine mutation lease. This adapter never acquires a second writer.
    // Synchronous archive work is dispatched by XmlHistoryStore to a worker, never a native UI context.
    /// <summary>Adapts a project mutation lease for History so both layers participate in the same write.</summary>
    internal sealed class EngineHistoryStorage : IHistoryStorage
    {
        private readonly IProjectStorage _storage;
        private readonly string _gameId;
        private readonly IProjectMutation _mutation;
        private readonly CancellationToken _cancellation;
        private bool _borrowed;

        internal EngineHistoryStorage(IProjectStorage storage, IProjectMutation mutation, CancellationToken cancellation, string gameId)
        {
            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));

            _mutation = mutation
                ?? throw new ArgumentNullException(nameof(mutation));

            _gameId = gameId
                ?? throw new ArgumentNullException(nameof(gameId));

            _cancellation = cancellation;
        }

        public IHistoryLease Acquire(CancellationToken cancellation = default)
        {
            if (Thread.CurrentThread.IsThreadPoolThread == false)
                throw new InvalidOperationException(
                    "Engine history IO must run on its owned worker.");

            cancellation.ThrowIfCancellationRequested();
            _cancellation.ThrowIfCancellationRequested();

            if (_borrowed)
                throw new InvalidOperationException(
                    "Nested borrowing of an engine mutation is forbidden.");

            _borrowed = true;

            return new Lease(this);
        }

        private sealed class Lease : IHistoryLease
        {
            private readonly EngineHistoryStorage _owner;
            private bool _disposed;

            internal Lease(EngineHistoryStorage owner)
            {
                _owner = owner
                    ?? throw new ArgumentNullException(nameof(owner));
            }

            public string GameId
                => _owner._gameId;

            public Stream? OpenRead(string path)
            {
                Check();
                ProjectResourcePolicy.ValidateFile(path);

                if (path != "state/base.html" && _owner._storage is IProjectStreamStorage streaming)
                    return streaming.OpenReadAsync(path, _owner._cancellation).GetAwaiter().GetResult();

                var bytes = _owner._storage.ReadAsync(path, _owner._cancellation).GetAwaiter().GetResult();

                if (bytes == null)
                    return null;

                if (path == "state/base.html")
                    bytes = GameArchive.Expand(bytes);

                return new MemoryStream(bytes, false);
            }

            public IReadOnlyList<string> ListChanges()
            {
                Check();
                var files = new List<string>();
                foreach (var directory in new[] { "state/applied", "state/redo" })
                {
                    var names = _owner._storage.ListAsync(directory, _owner._cancellation).GetAwaiter().GetResult();
                    files.AddRange(names.Where(name => Regex.IsMatch(name, "\\A[A-Za-z0-9_-]{1,128}\\.xml\\z", RegexOptions.CultureInvariant))
                        .Select(name => directory + "/" + name));
                }

                return files.AsReadOnly();
            }

            public void Replace(string path, byte[] bytes, string? expectedSha256)
            {
                Check();
                if (path == "state/base.html")
                    bytes = GameArchive.Pack(bytes);

                _owner._mutation.ReplaceAsync(path, bytes, expectedSha256).GetAwaiter().GetResult();
            }

            public void Delete(string path, string expectedSha256)
            {
                Check();
                _owner._mutation.DeleteAsync(path, expectedSha256).GetAwaiter().GetResult();
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                _owner._borrowed = false;
            }

            private void Check()
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(Lease));
            }
        }
    }
}
