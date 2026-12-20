using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Saves preview material and supplies thumbnails for stored resources.</summary>
    public sealed class ResourcePreviewStore
    {
        public const string SnapshotName = ".snap.png";
        public const string IconName = ".icon.png";
        private const int MaximumBytes = 32 * 1024 * 1024;
        private readonly ResourceBundleDto _bundle;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

        public ResourcePreviewStore(ResourceBundleDto bundle)
        {
            _bundle = bundle
                ?? throw new ArgumentNullException(nameof(bundle));
        }

        public Task SaveAsync(byte[] snapshot, byte[] icon, CancellationToken cancellation = default)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            if (icon == null)
                throw new ArgumentNullException(nameof(icon));
            if (IsPng(snapshot, false) == false || IsPng(icon, true) == false)
                throw new ArgumentException("Resource previews require bounded PNG images and an icon no larger than 256 pixels.");

            var ownedSnapshot = snapshot.ToArray();
            var ownedIcon = icon.ToArray();

            return Task.Run(async () =>
            {
                await _gate.WaitAsync(cancellation).ConfigureAwait(false);

                try
                {
                    CheckIdentity();
                    var latest = LatestPayloadWrite();
                    Write(SnapshotName, ownedSnapshot, latest, cancellation);
                    Write(IconName, ownedIcon, File.GetLastWriteTimeUtc(PathFor(SnapshotName)), cancellation);
                }
                finally
                {
                    _gate.Release();
                }
            }, cancellation);
        }

        public Task<byte[]?> ReadThumbnailAsync(CancellationToken cancellation = default)
        {
            return Task.Run(() =>
            {
                CheckIdentity();
                cancellation.ThrowIfCancellationRequested();
                var latest = LatestPayloadWrite();
                var icon = ReadSidecar(IconName, latest);
                if (icon != null)
                    return icon;
                var snapshot = ReadSidecar(SnapshotName, latest);
                if (snapshot != null)
                    return snapshot;

                foreach (var file in _bundle.Files.Where(file => file.Bytes <= 4 * 1024 * 1024
                    && Path.GetExtension(file.Name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp"))
                {
                    cancellation.ThrowIfCancellationRequested();
                    return Read(PathFor(file.Name), 4 * 1024 * 1024);
                }

                return null;
            }, cancellation);
        }

        internal void CopyTo(string destination)
        {
            CheckIdentity();
            foreach (var name in new[] { SnapshotName, IconName })
            {
                try
                {
                    var bytes = ReadSidecar(name, LatestPayloadWrite());
                    if (bytes == null)
                        continue;
                    var path = Path.Combine(destination, name);
                    Guard(path);
                    File.WriteAllBytes(path, bytes);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    // Optional preview metadata must not prevent publishing the actual resource.
                }
            }
        }

        private DateTime LatestPayloadWrite()
        {
            var latest = DateTime.MinValue;
            foreach (var file in _bundle.Files)
            {
                var info = new FileInfo(PathFor(file.Name));
                if (info.Exists == false)
                    throw new IOException("A resource file is no longer available.");
                if (info.LastWriteTimeUtc > latest)
                    latest = info.LastWriteTimeUtc;
            }

            return latest;
        }

        private byte[]? ReadSidecar(string name, DateTime latest)
        {
            var path = PathFor(name);
            var written = File.GetLastWriteTimeUtc(path);
            if (written < latest)
                return null;

            // A newer snapshot may have been published before its icon write was interrupted.
            if (name == IconName && written < File.GetLastWriteTimeUtc(PathFor(SnapshotName)))
                return null;

            var bytes = Read(path, name == IconName
                ? 2 * 1024 * 1024
                : MaximumBytes);

            return bytes != null && IsPng(bytes, name == IconName)
                ? bytes
                : null;
        }

        private void CheckIdentity()
        {
            var path = PathFor(".resource.json");

            var bytes = Read(path, 1024 * 1024)
                ?? throw new IOException("The resource is no longer available.");

            var metadata = JsonNode.Parse(bytes) as JsonObject;
            if (metadata?["id"]?.GetValue<string>() != _bundle.Id)
                throw new IOException("The resource changed since its preview was opened.");
        }

        private string PathFor(string name)
        {
            if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name || name is "." or ".."
                || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0)
                throw new IOException("A resource preview must remain directly inside its resource folder.");
            var path = Path.Combine(_bundle.Directory, name);
            Guard(path);

            return path;
        }

        private static byte[]? Read(string path, int maximum)
        {
            if (File.Exists(path) == false)
                return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > maximum)
                return null;
            using var output = new MemoryStream();
            var buffer = new byte[65536];
            int count;
            while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + count > maximum)
                    return null;
                output.Write(buffer, 0, count);
            }

            return output.ToArray();
        }

        private void Write(string name, byte[] png, DateTime minimumWrite, CancellationToken cancellation)
        {
            var path = PathFor(name);
            var previous = Read(path, MaximumBytes);
            if (previous != null && previous.SequenceEqual(png) && File.GetLastWriteTimeUtc(path) >= minimumWrite)
                return;
            var temporary = PathFor(".preview-" + Guid.NewGuid().ToString("N") + ".tmp");

            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(png, 0, png.Length);
                    stream.Flush(true);
                }
                cancellation.ThrowIfCancellationRequested();
                CheckIdentity();
                Guard(path);
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        private static bool IsPng(byte[] png, bool icon)
        {
            if (png.Length < 24 || png.Length > (icon
                ? 2 * 1024 * 1024
                : MaximumBytes) || png.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) == false
                || png[12] != 73 || png[13] != 72 || png[14] != 68 || png[15] != 82)
                return false;
            long width = ((long)png[16] << 24) | ((long)png[17] << 16) | ((long)png[18] << 8) | png[19];
            long height = ((long)png[20] << 24) | ((long)png[21] << 16) | ((long)png[22] << 8) | png[23];

            var maximum = icon
                ? 256
                : 16384;

            return width > 0 && height > 0 && width <= maximum && height <= maximum && width * height <= 64000000;
        }

        private static void Guard(string path)
        {
            var cursor = Path.GetFullPath(path);
            while (cursor.Length > 0)
            {
                if ((File.Exists(cursor) || Directory.Exists(cursor)) && (File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Resource preview paths cannot pass through links or reparse points.");

                cursor = Path.GetDirectoryName(cursor)
                    ?? "";
            }
        }
    }
}
