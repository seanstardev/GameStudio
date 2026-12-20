using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    // Entries own their watchers; all file IO and parsing run on worker threads.
    /// <summary>Caches source inventories and watches the corresponding files for changes.</summary>
    internal sealed class SourceInventoryCache : IDisposable
    {
        public event Action<Exception>? DiagnosticErrorEvt;
        private readonly ConcurrentDictionary<string, Inventory> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _gate = new();
        private bool _disposed;

        public void Prepare(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            _ = PrepareAsync(path);
        }

        public async Task<IReadOnlyList<SourceResourceDto>> GetResourcesAsync(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);

            var inventory = await Task.Run(() => GetInventory(path)).ConfigureAwait(false);

            return await inventory.GetResourcesAsync().ConfigureAwait(false);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                foreach (var entry in _entries.Values)
                    entry.Dispose();

                _entries.Clear();
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                foreach (var entry in _entries.Values)
                    entry.Dispose();
                _entries.Clear();
            }
        }

        private Inventory GetInventory(string path)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                return _entries.GetOrAdd(Path.GetFullPath(path), file => new Inventory(file));
            }
        }

        private async Task PrepareAsync(string path)
        {
            try
            {
                await GetResourcesAsync(path).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                if (error is not OperationCanceledException)
                    DiagnosticErrorEvt?.Invoke(error);
                // A pending click reports preparation errors; background work never opens UI.
            }
        }

        private sealed class Inventory : IDisposable
        {
            private readonly string _path;
            private readonly FileSystemWatcher _watcher;
            private readonly object _gate = new();
            private CancellationTokenSource _refreshCancellation = new();
            private Task<InventoryResultDto> _pending = Task.FromResult(new InventoryResultDto(Array.Empty<SourceResourceDto>(), null));
            private bool _disposed;

            public Inventory(string path)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(path);
                _path = path;

                _watcher = new FileSystemWatcher(Path.GetDirectoryName(path)
                    ?? throw new ArgumentException(
                        "Source inventory requires an absolute file path."), Path.GetFileName(path));

                _watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName;
                _watcher.Changed += (_, _) => Refresh();
                _watcher.Created += (_, _) => Refresh();
                _watcher.Deleted += (_, _) => Refresh();
                _watcher.Renamed += (_, _) => Refresh();
                _watcher.Error += (_, _) => Refresh();
                _watcher.EnableRaisingEvents = true;
                Refresh();
            }

            public async Task<IReadOnlyList<SourceResourceDto>> GetResourcesAsync()
            {
                while (true)
                {
                    Task<InventoryResultDto> pending;
                    lock (_gate)
                    {
                        ObjectDisposedException.ThrowIf(_disposed, this);
                        pending = _pending;
                    }

                    var result = await pending.ConfigureAwait(false);

                    lock (_gate)
                    {
                        ObjectDisposedException.ThrowIf(_disposed, this);
                        if (ReferenceEquals(pending, _pending) == false)
                            continue;

                        if (result.Error != null)
                            throw new InvalidDataException(
                                "The source inventory could not be prepared.", result.Error);

                        return result.Resources;
                    }
                }
            }

            public void Dispose()
            {
                lock (_gate)
                {
                    if (_disposed)
                        return;

                    _disposed = true;
                    _watcher.Dispose();
                    _refreshCancellation.Cancel();
                    _refreshCancellation.Dispose();
                }
            }

            private void Refresh()
            {
                lock (_gate)
                {
                    if (_disposed)
                        return;

                    _refreshCancellation.Cancel();
                    _refreshCancellation.Dispose();
                    _refreshCancellation = new CancellationTokenSource();
                    _pending = BuildAsync(_refreshCancellation.Token);
                }
            }

            private Task<InventoryResultDto> BuildAsync(CancellationToken token)
            {
                return Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(150, token).ConfigureAwait(false);

                        for (var attempt = 0; ; attempt++)
                        {
                            token.ThrowIfCancellationRequested();

                            try
                            {
                                var html = await File.ReadAllBytesAsync(_path, token).ConfigureAwait(false);
                                var resources = SourceContextCatalog.ReadResources(html);

                                return new InventoryResultDto(resources, null);
                            }
                            catch (Exception error) when (attempt < 2 && error is IOException or JsonException or InvalidDataException)
                            {
                                await Task.Delay(150, token).ConfigureAwait(false);
                            }
                        }
                    }
                    catch (Exception error)
                    {
                        return new InventoryResultDto(Array.Empty<SourceResourceDto>(), error);
                    }
                });
            }
        }

        private sealed record InventoryResultDto(IReadOnlyList<SourceResourceDto> Resources, Exception? Error);
    }
}
