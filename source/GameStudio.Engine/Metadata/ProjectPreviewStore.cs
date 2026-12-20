using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Reads and saves the preview image associated with a project.</summary>
    public sealed class ProjectPreviewStore
    {
        public const int MaximumBytes = 32 * 1024 * 1024;
        private readonly IProjectStorage _storage;

        public ProjectPreviewStore(IProjectStorage storage)
        {
            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));
        }

        public async Task<byte[]?> ReadAsync(CancellationToken cancellation = default)
        {
            var png = await _storage.ReadAsync("snap.png", cancellation).ConfigureAwait(false);
            if (png != null && IsPng(png) == false)
                throw new InvalidDataException(
                    "The game preview is not a supported PNG snap.");

            return png;
        }

        public Task SaveAsync(byte[] png, CancellationToken cancellation = default)
        {
            if (png == null)
                throw new ArgumentNullException(nameof(png));
            if (IsPng(png) == false)
                throw new ArgumentException(
                    "A PNG snap within the 32 MiB preview limit is required.", nameof(png));

            return new ProjectSnapshotStore(_storage).CaptureAsync(png, false, cancellation);
        }

        internal static bool IsPng(byte[] png)
        {
            if (png.Length < 24 || png.Length > MaximumBytes
                || png.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) == false
                || png[12] != 73 || png[13] != 72 || png[14] != 68 || png[15] != 82)
                return false;

            long width = ((long)png[16] << 24) | ((long)png[17] << 16) | ((long)png[18] << 8) | png[19];
            long height = ((long)png[20] << 24) | ((long)png[21] << 16) | ((long)png[22] << 8) | png[23];

            return width > 0 && width <= 16384 && height > 0 && height <= 16384 && width * height <= 64000000;
        }

    }
}
