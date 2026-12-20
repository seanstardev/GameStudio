using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal sealed class BlockingStorage : IProjectStorage
    {
        private readonly MemoryProjectStorage _inner;
        private readonly string _blockedPath;
        internal TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal BlockingStorage(MemoryProjectStorage inner, string blockedPath = "game.html")
        {
            _inner = inner
                ?? throw new ArgumentNullException(nameof(inner));

            _blockedPath = blockedPath
                ?? throw new ArgumentNullException(nameof(blockedPath));
        }

        public Task<byte[]?> ReadAsync(string path, CancellationToken cancellation = default)
            => _inner.ReadAsync(path, cancellation);

        public Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken cancellation = default)
            => _inner.ListAsync(directory, cancellation);

        public Task<ProjectResourceInfoDto?> InspectAsync(string path, CancellationToken cancellation = default)
            => _inner.InspectAsync(path, cancellation);

        public async Task<IProjectMutation> AcquireMutationAsync(CancellationToken cancellation = default)
        {
            var mutation = await _inner.AcquireMutationAsync(cancellation);

            return new Mutation(mutation, this);
        }

        private sealed class Mutation : IProjectMutation
        {
            private readonly IProjectMutation _inner;
            private readonly BlockingStorage _owner;

            internal Mutation(IProjectMutation inner, BlockingStorage owner)
            {
                _inner = inner
                    ?? throw new ArgumentNullException(nameof(inner));

                _owner = owner
                    ?? throw new ArgumentNullException(nameof(owner));
            }

            public Task Completion
                => _inner.Completion;

            public async Task ReplaceAsync(string path, byte[] content, string? expectedSha256, CancellationToken cancellation = default)
            {
                if (path == _owner._blockedPath)
                {
                    _owner.Entered.TrySetResult(true);
                    await _owner.Resume.Task;
                }

                await _inner.ReplaceAsync(path, content, expectedSha256, cancellation);
            }

            public Task DeleteAsync(string path, string expectedSha256, CancellationToken cancellation = default)
                => _inner.DeleteAsync(path, expectedSha256, cancellation);

            public void Dispose()
            {
                _inner.Dispose();
            }
        }
    }
}
