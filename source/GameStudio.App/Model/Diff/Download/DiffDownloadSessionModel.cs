using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    // Own one in-flight download batch per watch; callers never wait for unfinished network IO.
    /// <summary>Tracks downloaded responses available to the current browser session.</summary>
    internal sealed class DiffDownloadSessionModel : IDisposable
    {
        private readonly string _id;
        private DiffLinkReader _reader = new();
        private Task<DiffLinkReadDto>? _pending;
        private CancellationTokenSource? _lifetime;
        private IReadOnlyList<DiffDownloadLinkDto> _links = Array.Empty<DiffDownloadLinkDto>();
        private string? _page;
        private int _version;
        private bool _disposed;

        public DiffDownloadSessionModel(string id)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            _id = id;
            _reader.Begin(id);
        }

        public async Task<DiffLinkReadDto> ReadAvailableAsync(Uri page, int version,
            IReadOnlyList<DiffDownloadLinkDto> links, IDiffDownloadSource source, CancellationToken cancellation, bool oneShot = false)
        {
            ArgumentNullException.ThrowIfNull(page);
            ArgumentNullException.ThrowIfNull(links);
            ArgumentNullException.ThrowIfNull(source);
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellation.ThrowIfCancellationRequested();
            if (_page != page.AbsoluteUri || _version != version || _links.SequenceEqual(links) == false)
            {
                ClearPending();
                _reader = new DiffLinkReader();
                _reader.Begin(_id);
                _page = page.AbsoluteUri;
                _version = version;
                _links = Array.AsReadOnly(links.ToArray());
            }
            if (_pending == null)
            {
                _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                _pending = _reader.ReadAsync(_id, page, _links, source, _lifetime.Token);
            }
            if (!oneShot && _pending.IsCompleted == false)
                return new DiffLinkReadDto(Array.Empty<string>(), links.Count, 0, 0, true, null);

            // Only an explicit idle scan has no subsequent poll to collect a pending download.
            var ready = _pending;
            _pending = null;
            var lifetime = _lifetime;
            _lifetime = null;

            try
            {
                return await ready;
            }
            finally
            {
                lifetime?.Dispose();
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            ClearPending();
        }

        private void ClearPending()
        {
            _reader.Stop(_id);
            var pending = _pending;
            var lifetime = _lifetime;
            _pending = null;
            _lifetime = null;
            lifetime?.Cancel();
            if (pending == null || pending.IsCompleted)
            {
                _ = pending?.Exception;
                lifetime?.Dispose();
            }
            else
            {
                _ = pending.ContinueWith(task =>
                {
                    _ = task.Exception;
                    lifetime?.Dispose();
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
    }
}
