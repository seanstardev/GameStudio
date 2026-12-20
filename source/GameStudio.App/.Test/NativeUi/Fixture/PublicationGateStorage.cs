using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    // Wraps only the private fixture's writer; production source has no test pause switch.
    internal sealed class PublicationGateStorage : IProjectStorage
    {
        private readonly IProjectStorage _inner;
        private int _entered;

        internal TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal PublicationGateStorage(IProjectStorage inner)
        {
            _inner = inner
                ?? throw new ArgumentNullException(nameof(inner));
        }

        public Task<byte[]?> ReadAsync(string path, CancellationToken cancellation = default)
            => _inner.ReadAsync(path, cancellation);

        public Task<IReadOnlyList<string>> ListAsync(string path, CancellationToken cancellation = default)
            => _inner.ListAsync(path, cancellation);

        public Task<ProjectResourceInfoDto?> InspectAsync(string path, CancellationToken cancellation = default)
            => _inner.InspectAsync(path, cancellation);

        public async Task<IProjectMutation> AcquireMutationAsync(CancellationToken cancellation = default)
        {
            var mutation = await _inner.AcquireMutationAsync(cancellation);

            return new Mutation(this, mutation);
        }

        private sealed class Mutation : IProjectMutation
        {
            private readonly PublicationGateStorage _owner;
            private readonly IProjectMutation _inner;

            internal Mutation(PublicationGateStorage owner, IProjectMutation inner)
            {
                _owner = owner
                    ?? throw new ArgumentNullException(nameof(owner));

                _inner = inner
                    ?? throw new ArgumentNullException(nameof(inner));
            }

            public Task Completion
                => _inner.Completion;

            public async Task ReplaceAsync(string path, byte[] content, string? expectedSha256, CancellationToken cancellation = default)
            {
                if (path == "game.html" && Interlocked.Exchange(ref _owner._entered, 1) == 0)
                {
                    _owner.Entered.TrySetResult(true);
                    await _owner.Release.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellation);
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
