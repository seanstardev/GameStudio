using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Performs staged filesystem changes while holding workspace admission.</summary>
    internal sealed class FileWorkspaceMutation : IWorkspaceMutation
    {
        private readonly string _root;
        private readonly string _projects;
        private readonly IWorkspaceLease _lease;
        private readonly IWorkspaceRecycleBin? _recycleBin;
        private readonly object _gate = new();
        private readonly Dictionary<string, string> _baselines = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string?> _created = new(StringComparer.Ordinal);
        private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task _tail = Task.CompletedTask;
        private bool _closed;

        internal FileWorkspaceMutation(string root, string projects, IWorkspaceLease lease, IWorkspaceRecycleBin? recycleBin = null)
        {
            _recycleBin = recycleBin;

            _root = root
                  ?? throw new ArgumentNullException(nameof(root));

            _projects = projects
                  ?? throw new ArgumentNullException(nameof(projects));

            _lease = lease
                  ?? throw new ArgumentNullException(nameof(lease));
        }

        public Task Completion
            => _completion.Task;

        public Task CreateStagingAsync(string name, byte[] html, CancellationToken cancellation = default)
        {
            ProjectNamePolicy.ValidateEntry(name);

            if (name.StartsWith(".new-game-", StringComparison.Ordinal) == false)
                throw new ArgumentException(
                    "Creation requires an operation-owned staging name.", nameof(name));
            if (html == null)
                throw new ArgumentNullException(nameof(html));
            if (html.Length > ContainerCodec.MaximumBytes)
                throw new ArgumentException(
                    "Game exceeds the project size limit.", nameof(html));

            var owned = html.ToArray();

            return Enqueue(() =>
            {
                var target = Resolve(name);

                if (Directory.Exists(target) || File.Exists(target))
                    throw new IOException(
                        "The staging destination already exists; it was not changed.");

                Directory.CreateDirectory(_projects);
                Resolve(name);
                Directory.CreateDirectory(target);
                _created.Add(name, null);
                AtomicFileIO.Replace(_root, Path.Combine(target, "game.html"), owned, null, ContainerCodec.MaximumBytes, cancellation);
                _created[name] = ContentIdentity.Hash(owned);
                var state = Path.Combine(target, "state");
                AtomicFileIO.Check(_root, state);
                Directory.CreateDirectory(state);
                var baseline = GameArchive.Pack(owned);
                _baselines[name] = ContentIdentity.Hash(baseline);
                AtomicFileIO.Replace(_root, Path.Combine(state, "base.html"), baseline, null, ContainerCodec.MaximumBytes, cancellation);
            }, cancellation);
        }

        public Task RecycleAsync(string name, string expectedSourceHash, int expectedCheckpointCount, CancellationToken cancellation = default)
            => DeleteProjectAsync(name, expectedSourceHash, expectedCheckpointCount, false, cancellation);

        public Task DeletePermanentlyAsync(string name, string expectedSourceHash, int expectedCheckpointCount, CancellationToken cancellation = default)
            => DeleteProjectAsync(name, expectedSourceHash, expectedCheckpointCount, true, cancellation);

        public Task MoveAsync(string source, string destination, CancellationToken cancellation = default)
        {
            ProjectNamePolicy.ValidateEntry(source);
            ProjectNamePolicy.ValidateEntry(destination);

            return Enqueue(() =>
            {
                var from = Resolve(source);
                var to = Resolve(destination);

                if (File.Exists(to) || Directory.Exists(to))
                    throw new IOException(
                        "The destination already exists; it was not overwritten.");

                if (_created.ContainsKey(source) && (!_baselines.TryGetValue(source, out var expected)
                    || AtomicFileIO.Hash(Path.Combine(from, "state", "base.html"), ContainerCodec.MaximumBytes, cancellation) != expected))
                    throw new IOException(
                        "The staged HTML baseline changed before publication.");

                cancellation.ThrowIfCancellationRequested();
                Directory.Move(from, to);
                _created.Remove(source);
                _baselines.Remove(source);
            }, cancellation);
        }

        public Task RemoveOwnedStagingAsync(string name, CancellationToken cancellation = default)
        {
            ProjectNamePolicy.ValidateEntry(name);

            return Enqueue(() =>
            {
                if (_created.TryGetValue(name, out var expectedGame) == false)
                    return;

                var target = Resolve(name);

                if (Directory.Exists(target) == false)
                    return;

                var state = Path.Combine(target, "state");
                var baseline = Path.Combine(state, "base.html");
                AtomicFileIO.Check(_root, baseline);
                if (Directory.EnumerateFileSystemEntries(target).Any(path => path != Path.Combine(target, "game.html") && path != state)
                    || Directory.Exists(state) && Directory.EnumerateFileSystemEntries(state).Any(path => path != baseline))
                    throw new IOException(
                        "Staging contains unexpected data; it was retained for recovery: " + name);

                if (File.Exists(baseline))
                {
                    if (!_baselines.TryGetValue(name, out var hash) || AtomicFileIO.Hash(baseline, ContainerCodec.MaximumBytes, cancellation) != hash)
                        throw new IOException("Staged baseline changed; it was retained for recovery: " + name);
                }

                var game = Path.Combine(target, "game.html");

                if (File.Exists(game))
                {
                    if (expectedGame == null || AtomicFileIO.Hash(game, ContainerCodec.MaximumBytes, cancellation) != expectedGame)
                        throw new IOException(
                            "Staged game changed or was not verified; it was retained for recovery: " + name);

                    File.Delete(game);
                }
                if (File.Exists(baseline))
                    File.Delete(baseline);
                if (Directory.Exists(state))
                    Directory.Delete(state);

                Directory.Delete(target);
                _created.Remove(name);
                _baselines.Remove(name);
            }, cancellation);
        }

        public void Dispose()
        {
            Task tail;

            lock (_gate)
            {
                if (_closed)
                    return;

                _closed = true;
                tail = _tail;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await tail.ConfigureAwait(false);
                    _lease.Dispose();

                    await _lease.Completion.ConfigureAwait(false);
                    _completion.TrySetResult(true);
                }
                catch (Exception error)
                {
                    _completion.TrySetException(error);
                }
            });
        }

        private Task DeleteProjectAsync(string name, string expectedSourceHash, int expectedCheckpointCount, bool permanently, CancellationToken cancellation)
        {
            ProjectNamePolicy.Validate(name);
            if (expectedSourceHash == null)
                throw new ArgumentNullException(nameof(expectedSourceHash));

            return Enqueue(() =>
            {
                var folder = Resolve(name);
                CheckRecycleTree(folder, cancellation);
                var checkpoints = Path.Combine(folder, "checkpoint");

                var count = Directory.Exists(checkpoints)
                    ? Directory.GetDirectories(checkpoints).Length
                    : 0;

                if (count != expectedCheckpointCount)
                    throw new IOException(
                        "The checkpoint count changed after confirmation. Open the game and confirm again.");
                if (AtomicFileIO.Hash(Path.Combine(folder, "game.html"), ContainerCodec.MaximumBytes, cancellation) != expectedSourceHash)
                    throw new IOException(
                        "The game changed before deletion. Open it and confirm again.");
                cancellation.ThrowIfCancellationRequested();
                if (permanently)
                    DeleteCheckedTree(folder);
                else
                {
                    var recycleBin = _recycleBin
                        ?? throw new PlatformNotSupportedException(
                            "This workspace has no Recycle Bin service. Nothing was permanently deleted.");

                    recycleBin.Recycle(folder);
                }
            }, cancellation);
        }

        private void DeleteCheckedTree(string folder)
        {
            AtomicFileIO.Check(_root, folder);
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                AtomicFileIO.Check(_root, path);
                if (Directory.Exists(path))
                    DeleteCheckedTree(path);
                else
                    File.Delete(path);
            }
            AtomicFileIO.Check(_root, folder);
            Directory.Delete(folder);
        }

        private void CheckRecycleTree(string folder, CancellationToken cancellation)
        {
            AtomicFileIO.Check(_root, folder);
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                cancellation.ThrowIfCancellationRequested();
                AtomicFileIO.Check(_root, path);
                if (Directory.Exists(path))
                    CheckRecycleTree(path, cancellation);
            }
        }

        private Task Enqueue(Action work, CancellationToken cancellation)
        {
            lock (_gate)
            {
                if (_closed)
                    throw new ObjectDisposedException(nameof(FileWorkspaceMutation));

                var result = RunAsync(_tail, work, cancellation);

                _tail = result.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

                return result;
            }
        }

        private string Resolve(string name)
        {
            if (Directory.Exists(_root) == false)
                throw new DirectoryNotFoundException(
                    "The authorised workspace disappeared; it must not be recreated by a pending operation.");

            var target = Path.Combine(_projects, name);
            AtomicFileIO.Check(_root, target);
            AtomicFileIO.Check(_root, Path.Combine(target, "game.html"));

            return target;
        }

        private static async Task RunAsync(Task previous, Action work, CancellationToken cancellation)
        {
            await previous.ConfigureAwait(false);

            await Task.Run(work, cancellation).ConfigureAwait(false);
        }
    }
}
