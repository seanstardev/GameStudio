using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal sealed class AcceptedSaveStorage : IProjectStorage, IProjectStreamStorage
    {
        private readonly IProjectStorage _inner;
        private readonly string _path;
        private int _entered;

        internal TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Fail { get; set; }
        internal bool CorruptStage { get; set; }

        internal AcceptedSaveStorage(IProjectStorage inner, string path)
        {
            _inner = inner
                ?? throw new ArgumentNullException(nameof(inner));

            _path = path
                ?? throw new ArgumentNullException(nameof(path));
        }

        public Task<byte[]?> ReadAsync(string path, CancellationToken cancellation = default)
            => _inner.ReadAsync(path, cancellation);

        public async Task<Stream?> OpenReadAsync(string path, CancellationToken cancellation = default)
        {
            if (_inner is IProjectStreamStorage streaming)
                return await streaming.OpenReadAsync(path, cancellation);

            var bytes = await _inner.ReadAsync(path, cancellation);

            return bytes == null
                ? null
                : new MemoryStream(bytes, false);
        }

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
            private readonly AcceptedSaveStorage _owner;
            private readonly IProjectMutation _inner;

            internal Mutation(AcceptedSaveStorage owner, IProjectMutation inner)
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
                if (path == _owner._path && Interlocked.Exchange(ref _owner._entered, 1) == 0)
                {
                    _owner.Entered.TrySetResult(true);
                    await _owner.Release.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellation);

                    if (_owner.Fail)
                        throw new IOException(
                            "Injected accepted-save publication failure.");
                }

                await _inner.ReplaceAsync(path, content, expectedSha256, cancellation);

                if (path == "state/transition.xml" && _owner.CorruptStage && _owner._inner is MemoryProjectStorage memory)
                    memory.Seed("state/stage.xml", "corrupted staged History");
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
