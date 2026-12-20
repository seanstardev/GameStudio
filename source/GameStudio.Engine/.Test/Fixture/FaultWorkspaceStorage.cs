using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal sealed class FaultWorkspaceStorage : IWorkspaceStorage
    {
        private readonly FileWorkspaceStorage _inner;
        private readonly string _root;

        internal bool FailCreateBefore { get; set; }
        internal bool FailCreateAfter { get; set; }
        internal bool AddUnexpectedStagingFile { get; set; }
        internal bool ChangeStagedGame { get; set; }
        internal int FailMoveBefore { get; set; }
        internal int FailMoveAfter { get; set; }
        internal bool FailRelease { get; set; }
        internal int Moves { get; private set; }
        internal CancellationTokenSource? CancelAfterCreate { get; set; }
        internal IProjectStorage? ProjectOverride { get; set; }
        internal bool ChangeOnSecondRead { get; set; }
        internal bool AmbiguousCatalog { get; set; }
        internal bool FailListAfterMove { get; set; }
        internal string? LastStaging { get; private set; }

        internal FaultWorkspaceStorage(string root)
        {
            _root = root
                  ?? throw new ArgumentNullException(nameof(root));

            _inner = new FileWorkspaceStorage(root);
        }

        public async Task<IReadOnlyList<WorkspaceEntryDto>> ListAsync(CancellationToken cancellation = default)
        {
            if (FailListAfterMove && Moves != 0)
                throw new IOException(
                    "Injected recovery-location read failure.");

            var entries = await _inner.ListAsync(cancellation);

            if (AmbiguousCatalog == false)
                return entries;

            var copy = new List<WorkspaceEntryDto>(entries)
            {
                new WorkspaceEntryDto("VALID", WorkspaceEntryKindEnum.Project)
            };

            return copy.AsReadOnly();
        }

        public Task<byte[]?> ReadGameAsync(string name, CancellationToken cancellation = default)
            => _inner.ReadGameAsync(name, cancellation);

        public IProjectStorage ProjectStorage(string name)
        {
            var storage = ProjectOverride
                  ?? _inner.ProjectStorage(name);

            return ChangeOnSecondRead
                ? new ChangedReadStorage(storage)
                : storage;
        }

        public Task<IWorkspaceLease> AcquireProjectLeaseAsync(string name, bool exclusive, CancellationToken cancellation = default)
            => _inner.AcquireProjectLeaseAsync(name, exclusive, cancellation);

        public async Task<IWorkspaceMutation> AcquireMutationAsync(CancellationToken cancellation = default)
        {
            var mutation = await _inner.AcquireMutationAsync(cancellation);

            return new Mutation(this, mutation);
        }

        private sealed class Mutation : IWorkspaceMutation
        {
            private readonly FaultWorkspaceStorage _owner;
            private readonly IWorkspaceMutation _inner;
            private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private int _closed;

            internal Mutation(FaultWorkspaceStorage owner, IWorkspaceMutation inner)
            {
                _owner = owner
                      ?? throw new ArgumentNullException(nameof(owner));

                _inner = inner
                      ?? throw new ArgumentNullException(nameof(inner));
            }

            public Task Completion
                => _completion.Task;

            public async Task CreateStagingAsync(string name, byte[] html, CancellationToken cancellation = default)
            {
                _owner.LastStaging = name;

                if (_owner.FailCreateBefore)
                    throw new IOException(
                        "Injected disk failure before staging write.");

                await _inner.CreateStagingAsync(name, html, cancellation);

                if (_owner.AddUnexpectedStagingFile)
                    await File.WriteAllTextAsync(Path.Combine(_owner._root, "games", name, "unexpected.txt"), "retain me");

                if (_owner.ChangeStagedGame)
                    await File.AppendAllTextAsync(Path.Combine(_owner._root, "games", name, "game.html"), "\n<!-- changed staging content -->");

                _owner.CancelAfterCreate?.Cancel();

                if (_owner.FailCreateAfter)
                    throw new IOException(
                        "Injected disk failure after staging write.");
            }

            public async Task MoveAsync(string source, string destination, CancellationToken cancellation = default)
            {
                var count = ++_owner.Moves;

                if (count == _owner.FailMoveBefore)
                    throw new IOException(
                        "Injected directory move failure.");

                await _inner.MoveAsync(source, destination, cancellation);

                if (count == _owner.FailMoveAfter)
                    throw new IOException(
                        "Injected failure after completed directory move.");
            }

            public Task RecycleAsync(string name, string expectedSourceHash, int expectedCheckpointCount, CancellationToken cancellation = default)
                => _inner.RecycleAsync(name, expectedSourceHash, expectedCheckpointCount, cancellation);

            public Task DeletePermanentlyAsync(string name, string expectedSourceHash, int expectedCheckpointCount, CancellationToken cancellation = default)
                => _inner.DeletePermanentlyAsync(name, expectedSourceHash, expectedCheckpointCount, cancellation);

            public Task RemoveOwnedStagingAsync(string name, CancellationToken cancellation = default)
                => _inner.RemoveOwnedStagingAsync(name, cancellation);

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _closed, 1) != 0)
                    return;

                _inner.Dispose();

                _ = Task.Run(async () =>
                {
                    try
                    {
                        await _inner.Completion;

                        if (_owner.FailRelease)
                            throw new IOException(
                                "Injected release failure after inner lease drained.");

                        _completion.TrySetResult(true);
                    }
                    catch (Exception error)
                    {
                        _completion.TrySetException(error);
                    }
                });
            }
        }

        private sealed class ChangedReadStorage : IProjectStorage
        {
            private readonly IProjectStorage _inner;
            private int _reads;

            internal ChangedReadStorage(IProjectStorage inner)
            {
                _inner = inner
                      ?? throw new ArgumentNullException(nameof(inner));
            }

            public async Task<byte[]?> ReadAsync(string path, CancellationToken cancellation = default)
            {
                var bytes = await _inner.ReadAsync(path, cancellation);

                if (path == "game.html" && Interlocked.Increment(ref _reads) >= 2 && bytes != null)
                    return System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(bytes) + "\n<!-- changed -->");

                return bytes;
            }

            public Task<ProjectResourceInfoDto?> InspectAsync(string path, CancellationToken cancellation = default)
                => _inner.InspectAsync(path, cancellation);

            public Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken cancellation = default)
                => _inner.ListAsync(directory, cancellation);

            public Task<IProjectMutation> AcquireMutationAsync(CancellationToken cancellation = default)
                => _inner.AcquireMutationAsync(cancellation);
        }
    }
}
