using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    // Admission/lifetime adapter, not a second file or transaction implementation.
    /// <summary>Limits storage operations to the project selected by its workspace owner.</summary>
    internal sealed class ProjectStorageScope : IProjectStorage, IProjectStreamStorage, IDisposable
    {
        private readonly IProjectStorage _inner;
        private readonly object _gate = new();
        private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _uses;
        private int _mutations;
        private bool _closed;

        internal ProjectStorageScope(IProjectStorage inner)
        {
            _inner = inner
                ?? throw new ArgumentNullException(nameof(inner));
        }

        internal Task Completion
            => _completion.Task;

        public Task<byte[]?> ReadAsync(string path, CancellationToken cancellation = default)
        {
            Enter();

            return ReadCoreAsync(path, cancellation);
        }

        public Task<Stream?> OpenReadAsync(string path, CancellationToken cancellation = default)
        {
            Enter();

            return OpenReadCoreAsync(path, cancellation);
        }

        public Task<ProjectResourceInfoDto?> InspectAsync(string path, CancellationToken cancellation = default)
        {
            Enter();

            return InspectCoreAsync(path, cancellation);
        }

        public Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken cancellation = default)
        {
            Enter();

            return ListCoreAsync(directory, cancellation);
        }

        public Task<IProjectMutation> AcquireMutationAsync(CancellationToken cancellation = default)
        {
            Enter(true);

            return AcquireCoreAsync(cancellation);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _closed = true;

                if (_uses == 0)
                    _completion.TrySetResult(true);
            }
        }

        private async Task<byte[]?> ReadCoreAsync(string path, CancellationToken cancellation)
        {
            try
            {
                return await _inner.ReadAsync(path, cancellation).ConfigureAwait(false);
            }
            finally
            {
                Exit();
            }
        }

        private async Task<Stream?> OpenReadCoreAsync(string path, CancellationToken cancellation)
        {
            Stream? input = null;
            var transferred = false;

            try
            {
                if (_inner is IProjectStreamStorage streaming)
                    input = await streaming.OpenReadAsync(path, cancellation).ConfigureAwait(false);
                else
                {
                    var bytes = await _inner.ReadAsync(path, cancellation).ConfigureAwait(false);

                    if (bytes != null)
                        input = new MemoryStream(bytes, false);
                }

                if (input == null)
                    return null;

                var result = new ReadStream(this, input);
                transferred = true;

                return result;
            }
            finally
            {
                if (transferred == false)
                {
                    try
                    {
                        input?.Dispose();
                    }
                    finally
                    {
                        Exit();
                    }
                }
            }
        }

        private async Task<ProjectResourceInfoDto?> InspectCoreAsync(string path, CancellationToken cancellation)
        {
            try
            {
                return await _inner.InspectAsync(path, cancellation).ConfigureAwait(false);
            }
            finally
            {
                Exit();
            }
        }

        private async Task<IReadOnlyList<string>> ListCoreAsync(string directory, CancellationToken cancellation)
        {
            try
            {
                return await _inner.ListAsync(directory, cancellation).ConfigureAwait(false);
            }
            finally
            {
                Exit();
            }
        }

        private async Task<IProjectMutation> AcquireCoreAsync(CancellationToken cancellation)
        {
            try
            {
                var mutation = await _inner.AcquireMutationAsync(cancellation).ConfigureAwait(false);

                return new Mutation(this, mutation);
            }
            catch
            {
                Exit(true);

                throw;
            }
        }

        private void Enter(bool mutation = false)
        {
            lock (_gate)
            {
                // An admitted store operation still needs its verification reads while closing.
                if (_closed && (mutation || _mutations == 0))
                    throw new ObjectDisposedException(nameof(ProjectStorageScope));

                _uses++;

                if (mutation)
                    _mutations++;
            }
        }

        private void Exit(bool mutation = false)
        {
            lock (_gate)
            {
                _uses--;

                if (mutation)
                    _mutations--;

                if (_closed && _uses == 0)
                    _completion.TrySetResult(true);
            }
        }

        // A caller-owned stream keeps the workspace capability alive until its handle is disposed.
        private sealed class ReadStream : Stream
        {
            private readonly ProjectStorageScope _owner;
            private readonly Stream _inner;
            private int _closed;

            internal ReadStream(ProjectStorageScope owner, Stream inner)
            {
                _owner = owner
                    ?? throw new ArgumentNullException(nameof(owner));

                _inner = inner
                    ?? throw new ArgumentNullException(nameof(inner));
            }

            public override bool CanRead
                => _inner.CanRead;

            public override bool CanSeek
                => _inner.CanSeek;

            public override bool CanWrite
                => false;

            public override long Length
                => _inner.Length;

            public override long Position
            {
                get
                    => _inner.Position;
                set
                    => _inner.Position = value;
            }

            public override int Read(byte[] buffer, int offset, int count)
                => _inner.Read(buffer, offset, count);

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellation)
                => _inner.ReadAsync(buffer, offset, count, cancellation);

            public override long Seek(long offset, SeekOrigin origin)
                => _inner.Seek(offset, origin);

            public override void Flush() { }

            public override void SetLength(long value)
                => throw new NotSupportedException(
                    "Scoped project streams are read-only.");

            public override void Write(byte[] buffer, int offset, int count)
                => throw new NotSupportedException(
                    "Scoped project streams are read-only.");

            protected override void Dispose(bool disposing)
            {
                if (disposing && Interlocked.Exchange(ref _closed, 1) == 0)
                {
                    try
                    {
                        _inner.Dispose();
                    }
                    finally
                    {
                        _owner.Exit();
                    }
                }

                base.Dispose(disposing);
            }
        }

        private sealed class Mutation : IProjectMutation, IProjectTimestampMutation
        {
            private readonly ProjectStorageScope _owner;
            private readonly IProjectMutation _inner;
            private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private int _closed;

            internal Mutation(ProjectStorageScope owner, IProjectMutation inner)
            {
                _owner = owner
                    ?? throw new ArgumentNullException(nameof(owner));

                _inner = inner
                    ?? throw new ArgumentNullException(nameof(inner));
            }

            public Task Completion
                => _completion.Task;

            public Task ReplaceAsync(string path, byte[] content, string? expectedSha256, CancellationToken cancellation = default)
            {
                Active();

                return _inner.ReplaceAsync(path, content, expectedSha256, cancellation);
            }

            public Task DeleteAsync(string path, string expectedSha256, CancellationToken cancellation = default)
            {
                Active();

                return _inner.DeleteAsync(path, expectedSha256, cancellation);
            }

            public Task SetModifiedAtAsync(string path, DateTimeOffset modifiedAtUtc, string expectedSha256, CancellationToken cancellation = default)
            {
                Active();

                var timestamps = _inner as IProjectTimestampMutation
                    ?? throw new NotSupportedException(
                        "The project storage cannot preserve snapshot timestamps.");

                return timestamps.SetModifiedAtAsync(path, modifiedAtUtc, expectedSha256, cancellation);
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _closed, 1) != 0)
                    return;

                _ = Task.Run(async () =>
                {
                    try
                    {
                        _inner.Dispose();

                        await _inner.Completion.ConfigureAwait(false);
                        _completion.TrySetResult(true);
                    }
                    catch (Exception error)
                    {
                        _completion.TrySetException(error);
                    }
                    finally
                    {
                        _owner.Exit(true);
                    }
                });
            }

            private void Active()
            {
                if (Volatile.Read(ref _closed) != 0)
                    throw new ObjectDisposedException(nameof(Mutation));
            }
        }
    }
}
