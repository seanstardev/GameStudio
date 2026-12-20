using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal sealed class MemoryProjectStorage : IProjectStorage, IProjectStreamStorage
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);
        private readonly SemaphoreSlim _writer = new(1, 1);
        private readonly object _gate = new();
        private int _gameWrites;
        private readonly Dictionary<string, DateTimeOffset> _modified = new(StringComparer.Ordinal);
        private long _ticks;

        internal int FailGameWrite { get; set; }
        internal bool FailAfterWrite { get; set; }
        internal Action<string>? BeforeWrite { get; set; }
        internal Action<string>? AfterWrite { get; set; }
        internal Action<string>? AfterDelete { get; set; }
        internal Exception? ReleaseError { get; set; }
        internal List<string> Writes { get; } = new();
        internal List<string> Reads { get; } = new();

        internal void Seed(string path, string text)
        {
            lock (_gate)
            {
                _files[path] = Encoding.UTF8.GetBytes(text);
                _modified[path] = DateTimeOffset.UnixEpoch.AddTicks(++_ticks);
            }
        }

        internal string? Text(string path)
        {
            lock (_gate)
            {
                return _files.TryGetValue(path, out var bytes)
                    ? Encoding.UTF8.GetString(bytes)
                    : null;
            }
        }

        public Task<byte[]?> ReadAsync(string path, CancellationToken cancellation = default)
        {
            ProjectResourcePolicy.ValidateFile(path);
            cancellation.ThrowIfCancellationRequested();

            lock (_gate)
            {
                Reads.Add(path);
                return Task.FromResult(_files.TryGetValue(path, out var bytes)
                    ? bytes.ToArray()
                    : null);
            }
        }

        public Task<Stream?> OpenReadAsync(string path, CancellationToken cancellation = default)
        {
            ProjectResourcePolicy.ValidateFile(path);
            cancellation.ThrowIfCancellationRequested();

            lock (_gate)
            {
                return Task.FromResult<Stream?>(_files.TryGetValue(path, out var bytes)
                    ? new MemoryStream(bytes.ToArray(), false)
                    : null);
            }
        }

        public Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken cancellation = default)
        {
            ProjectResourcePolicy.ValidateDirectory(directory);
            cancellation.ThrowIfCancellationRequested();
            var prefix = directory + "/";

            lock (_gate)
            {
                var names = _files.Keys.Where(path => path.StartsWith(prefix, StringComparison.Ordinal))
                    .Select(path => path.Substring(prefix.Length)).Where(path => path.Contains('/') == false)
                    .OrderBy(path => path, StringComparer.Ordinal).ToArray();

                return Task.FromResult<IReadOnlyList<string>>(Array.AsReadOnly(names));
            }
        }

        public Task<ProjectResourceInfoDto?> InspectAsync(string path, CancellationToken cancellation = default)
        {
            ProjectResourcePolicy.ValidateFile(path);
            cancellation.ThrowIfCancellationRequested();

            lock (_gate)
            {
                return Task.FromResult(_files.TryGetValue(path, out var bytes)
                    ? new ProjectResourceInfoDto(bytes.Length, _modified[path])
                    : null);
            }
        }

        public async Task<IProjectMutation> AcquireMutationAsync(CancellationToken cancellation = default)
        {
            await _writer.WaitAsync(cancellation).ConfigureAwait(false);

            return new Mutation(this);
        }

        private sealed class Mutation : IProjectMutation, IProjectTimestampMutation
        {
            private readonly MemoryProjectStorage _owner;
            private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private bool _disposed;

            public Task Completion
                => _completion.Task;

            internal Mutation(MemoryProjectStorage owner)
            {
                _owner = owner
                    ?? throw new ArgumentNullException(nameof(owner));
            }

            public Task SetModifiedAtAsync(string path, DateTimeOffset modifiedAtUtc, string expectedSha256, CancellationToken cancellation = default)
            {
                ProjectResourcePolicy.ValidateFile(path);
                cancellation.ThrowIfCancellationRequested();

                lock (_owner._gate)
                {
                    Active();
                    if (Hash(path) != expectedSha256)
                        throw new IOException("The file changed before its timestamp could be preserved.");
                    _owner._modified[path] = modifiedAtUtc;
                }

                return Task.CompletedTask;
            }

            public Task ReplaceAsync(string path, byte[] content, string? expectedSha256, CancellationToken cancellation = default)
            {
                ProjectResourcePolicy.ValidateFile(path);
                cancellation.ThrowIfCancellationRequested();

                lock (_owner._gate)
                {
                    Active();
                    _owner.BeforeWrite?.Invoke(path);

                    if (Hash(path) != expectedSha256)
                        throw new IOException(
                            "Files changed before commit.");

                    var fail = path == "game.html" && ++_owner._gameWrites == _owner.FailGameWrite;

                    if (fail && _owner.FailAfterWrite == false)
                        throw new IOException(
                            "Injected game write failure.");

                    _owner._files[path] = content.ToArray();
                    _owner._modified[path] = DateTimeOffset.UnixEpoch.AddTicks(++_owner._ticks);
                    _owner.Writes.Add(path);
                    _owner.AfterWrite?.Invoke(path);

                    if (fail)
                        throw new IOException(
                            "Injected failure after committed image.");
                }

                return Task.CompletedTask;
            }

            public Task DeleteAsync(string path, string expectedSha256, CancellationToken cancellation = default)
            {
                ProjectResourcePolicy.ValidateFile(path);
                cancellation.ThrowIfCancellationRequested();

                lock (_owner._gate)
                {
                    Active();

                    if (path == "game.html")
                        throw new UnauthorizedAccessException(
                            "Game deletion forbidden.");
                    if (Hash(path) != expectedSha256)
                        throw new IOException(
                            "Resource changed before delete.");

                    _owner._files.Remove(path);
                    _owner.Writes.Add("delete:" + path);
                    _owner.AfterDelete?.Invoke(path);
                }

                return Task.CompletedTask;
            }

            public void Dispose()
            {
                lock (_owner._gate)
                {
                    if (_disposed)
                        return;

                    _disposed = true;
                    _owner._writer.Release();
                    if (_owner.ReleaseError == null)
                        _completion.TrySetResult(true);
                    else
                        _completion.TrySetException(_owner.ReleaseError);
                }
            }

            private string? Hash(string path)
                => _owner._files.TryGetValue(path, out var bytes)
                    ? ContentIdentity.Hash(bytes)
                    : null;

            private void Active()
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(Mutation));
            }
        }
    }
}
