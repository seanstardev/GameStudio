using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Prepares the stored source export for a project when required.</summary>
    public sealed class SourceExportStore
    {
        private readonly IProjectStorage _storage;

        public SourceExportStore(IProjectStorage storage)
        {
            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));
        }

        public Task<SourceExportDto> EnsureAsync(string reference, CancellationToken cancellation = default)
        {
            if (reference == null)
                throw new ArgumentNullException(nameof(reference));

            return Task.Run(() => EnsureCoreAsync(reference, cancellation), cancellation);
        }

        private async Task<SourceExportDto> EnsureCoreAsync(string reference, CancellationToken cancellation)
        {
            var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

            try
            {
                var html = await _storage.ReadAsync("game.html", cancellation).ConfigureAwait(false)
                    ?? throw new FileNotFoundException(
                        "The standalone game.html is missing.");

                var export = await SourceExport.PrepareAsync(html, reference, cancellation).ConfigureAwait(false);

                var current = await _storage.ReadAsync("game.html", cancellation).ConfigureAwait(false);

                if (current == null || current.SequenceEqual(html) == false)
                    throw new IOException(
                        "The game changed during source preparation. Retry the upload.");

                return export;
            }
            finally
            {
                mutation.Dispose();

                await mutation.Completion.ConfigureAwait(false);
            }
        }
    }
}
