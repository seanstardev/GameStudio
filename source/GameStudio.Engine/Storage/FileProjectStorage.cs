using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Implements project storage and mutation admission on the local filesystem.</summary>
    public sealed class FileProjectStorage : IProjectStorage, IProjectStreamStorage
    {
        private readonly string _root;

        public FileProjectStorage(string root)
        {
            if (root == null)
                throw new ArgumentNullException(nameof(root));
            if (string.IsNullOrWhiteSpace(root))
                throw new ArgumentException(
                    "An authorised project root is required.", nameof(root));

            _root = Path.GetFullPath(root);
            RejectRootLinks();

            if (Directory.Exists(_root) == false)
                throw new DirectoryNotFoundException(
                    "The project root does not exist.");
        }

        public Task<Stream?> OpenReadAsync(string path, CancellationToken cancellation = default)
        {
            ProjectResourcePolicy.ValidateFile(path);

            return Task.Run<Stream?>(() =>
            {
                cancellation.ThrowIfCancellationRequested();
                var target = Resolve(path);

                if (File.Exists(target) == false)
                    return null;

                var stream = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);

                if (stream.Length > ProjectResourcePolicy.MaximumBytes(path))
                {
                    stream.Dispose();

                    throw new InvalidDataException(
                        "Project stream exceeds its resource limit.");
                }

                return stream;
            }, cancellation);
        }

        public Task<byte[]?> ReadAsync(string path, CancellationToken cancellation = default)
        {
            ProjectResourcePolicy.ValidateFile(path);

            return Task.Run(() =>
            {
                var target = Resolve(path);

                return File.Exists(target)
                    ? ReadBounded(target, ProjectResourcePolicy.MaximumBytes(path), cancellation)
                    : null;
            }, cancellation);
        }

        public Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken cancellation = default)
        {
            ProjectResourcePolicy.ValidateDirectory(directory);

            return Task.Run<IReadOnlyList<string>>(() =>
            {
                var target = Resolve(directory);

                if (Directory.Exists(target) == false)
                    return Array.Empty<string>();

                var names = new List<string>();

                foreach (var path in Directory.EnumerateFiles(target))
                {
                    cancellation.ThrowIfCancellationRequested();

                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                        names.Add(Path.GetFileName(path));
                }

                return Array.AsReadOnly(names.OrderBy(name => name, StringComparer.Ordinal).ToArray());
            }, cancellation);
        }

        public Task<ProjectResourceInfoDto?> InspectAsync(string path, CancellationToken cancellation = default)
        {
            ProjectResourcePolicy.ValidateFile(path);

            return Task.Run(() =>
            {
                var target = Resolve(path);

                if (File.Exists(target) == false)
                    return null;

                var info = new FileInfo(target);

                return new ProjectResourceInfoDto(info.Length, new DateTimeOffset(info.LastWriteTimeUtc));
            }, cancellation);
        }

        public async Task<IProjectMutation> AcquireMutationAsync(CancellationToken cancellation = default)
        {
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();

                try
                {
                    var handle = await Task.Run(() =>
                    {
                        var target = Resolve(".gamestudio-engine.lock");

                        return new FileStream(target, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    }, cancellation).ConfigureAwait(false);

                    if (cancellation.IsCancellationRequested)
                    {
                        handle.Dispose();
                        cancellation.ThrowIfCancellationRequested();
                    }

                    return new Mutation(this, handle);
                }
                catch (IOException error) when ((error.HResult & 0xffff) == 32 || (error.HResult & 0xffff) == 33 || (error.HResult & 0xffff) == 11)
                {
                    // Cooperating processes retain this file's identity; never unlink a live lock file.
                    await Task.Delay(25, cancellation).ConfigureAwait(false);
                }
            }
        }

        private string Resolve(string path)
        {
            var current = _root;
            RejectRootLinks();

            foreach (var part in path.Split('/').Where(part => part.Length > 0))
            {
                current = Path.Combine(current, part);
                RejectLink(current);
            }

            return current;
        }

        private void RejectRootLinks()
        {
            for (var directory = new DirectoryInfo(_root); directory != null; directory = directory.Parent)
                RejectLink(directory.FullName);
        }

        private static byte[] ReadBounded(string path, int maximum, CancellationToken cancellation)
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

            if (input.Length > maximum)
                throw new InvalidDataException(
                    "Project resource exceeds its bounded size limit.");

            using var output = new MemoryStream();
            var buffer = new byte[Math.Max(4096, Math.Min(81920, input.Length))];

            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                var count = input.Read(buffer, 0, buffer.Length);

                if (count == 0)
                    return output.ToArray();
                if (output.Length + count > maximum)
                    throw new InvalidDataException(
                        "Project resource grew beyond its bounded size limit.");

                output.Write(buffer, 0, count);
            }
        }

        private static void RejectLink(string path)
        {
            var attributes = new FileInfo(path).Attributes;

            if (attributes != (FileAttributes)(-1) && (attributes & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException(
                    "Symbolic links and junctions are not permitted in project operations.");
        }

        private sealed class Mutation : IProjectMutation, IProjectTimestampMutation
        {
            private readonly FileProjectStorage _owner;
            private readonly FileStream _handle;
            private readonly object _gate = new();
            private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private Task _tail = Task.CompletedTask;
            private bool _disposed;

            public Task Completion
                => _completion.Task;

            internal Mutation(FileProjectStorage owner, FileStream handle)
            {
                _owner = owner
                    ?? throw new ArgumentNullException(nameof(owner));

                _handle = handle
                    ?? throw new ArgumentNullException(nameof(handle));
            }

            public Task ReplaceAsync(string path, byte[] content, string? expectedSha256, CancellationToken cancellation = default)
            {
                ProjectResourcePolicy.ValidateFile(path);

                if (content == null)
                    throw new ArgumentNullException(nameof(content));

                if (content.Length > ProjectResourcePolicy.MaximumBytes(path))
                    throw new InvalidDataException(
                        "Project resource exceeds its bounded size limit.");

                var owned = content.ToArray();

                return Enqueue(() => AtomicFileIO.Replace(
                    _owner._root, _owner.Resolve(path), owned, expectedSha256,
                    ProjectResourcePolicy.MaximumBytes(path), cancellation), cancellation);
            }

            public Task SetModifiedAtAsync(string path, DateTimeOffset modifiedAtUtc, string expectedSha256, CancellationToken cancellation = default)
            {
                ProjectResourcePolicy.ValidateFile(path);
                if (expectedSha256 == null)
                    throw new ArgumentNullException(nameof(expectedSha256));

                return Enqueue(() =>
                {
                    var target = _owner.Resolve(path);
                    if (AtomicFileIO.Hash(target, ProjectResourcePolicy.MaximumBytes(path), cancellation) != expectedSha256)
                        throw new IOException(
                            "The resource changed before its timestamp could be preserved.");
                    cancellation.ThrowIfCancellationRequested();
                    File.SetLastWriteTimeUtc(target, modifiedAtUtc.UtcDateTime);
                }, cancellation);
            }

            public Task DeleteAsync(string path, string expectedSha256, CancellationToken cancellation = default)
            {
                ProjectResourcePolicy.ValidateFile(path);

                if (expectedSha256 == null)
                    throw new ArgumentNullException(nameof(expectedSha256));
                if (path == "game.html")
                    throw new UnauthorizedAccessException(
                        "The standalone game must never be deleted.");

                return Enqueue(() =>
                {
                    var target = _owner.Resolve(path);

                    if (AtomicFileIO.Hash(target, ProjectResourcePolicy.MaximumBytes(path), cancellation) != expectedSha256)
                        throw new IOException(
                            "The resource changed before deletion.");

                    cancellation.ThrowIfCancellationRequested();
                    File.Delete(target);
                }, cancellation);
            }

            public void Dispose()
            {
                Task pending;

                lock (_gate)
                {
                    if (_disposed)
                        return;

                    _disposed = true;
                    pending = _tail;
                }

                _ = Task.Run(() => ReleaseAsync(pending));
            }

            private Task Enqueue(Action operation, CancellationToken cancellation)
            {
                // This gate protects queue admission only, never file IO or a wait.
                lock (_gate)
                {
                    if (_disposed)
                        throw new ObjectDisposedException(nameof(Mutation));

                    var result = RunAsync(_tail, operation, cancellation);

                    _tail = result.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

                    return result;
                }
            }

            private static async Task RunAsync(Task previous, Action operation, CancellationToken cancellation)
            {
                await previous.ConfigureAwait(false);

                await Task.Run(operation, cancellation).ConfigureAwait(false);
            }

            private async Task ReleaseAsync(Task pending)
            {
                try
                {
                    await pending.ConfigureAwait(false);
                    _handle.Dispose();
                    _completion.TrySetResult(true);
                }
                catch (Exception error)
                {
                    _completion.TrySetException(error);
                }
            }
        }
    }
}
