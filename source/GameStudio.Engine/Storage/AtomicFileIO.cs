using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

namespace GameStudio.Engine
{
    /// <summary>Publishes file replacements through a temporary file at the destination.</summary>
    internal static class AtomicFileIO
    {
        internal static void Check(string root, string target)
        {
            var absoluteRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var absoluteTarget = Path.GetFullPath(target);

            var comparison = Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (absoluteTarget.StartsWith(absoluteRoot, comparison) == false)
                throw new UnauthorizedAccessException(
                    "The file operation escaped its authorised directory.");

            for (var current = absoluteTarget; string.IsNullOrEmpty(current) == false; current = Path.GetDirectoryName(current))
            {
                var attributes = new FileInfo(current).Attributes;
                // FileSystemInfo returns -1 for a missing path. Existing links, including dangling links, retain ReparsePoint.
                if (attributes != (FileAttributes)(-1) && (attributes & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException(
                        "Symbolic links and junctions are not permitted in atomic output.");
            }
        }

        internal static string? Hash(string path, int maximum, CancellationToken cancellation)
        {
            if (File.Exists(path) == false)
                return null;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

            if (stream.Length > maximum)
                throw new InvalidDataException(
                    "File content exceeds its bounded resource limit.");

            return Hash(stream, maximum, cancellation);
        }

        internal static string Hash(Stream stream, int maximum, CancellationToken cancellation)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));

            using var algorithm = SHA256.Create();

            var size = stream.CanSeek
                ? (int)Math.Max(4096, Math.Min(81920, stream.Length))
                : 81920;

            var buffer = new byte[size];
            long length = 0;

            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                var count = stream.Read(buffer, 0, buffer.Length);

                if (count == 0)
                    break;

                length += count;

                if (length > maximum)
                    throw new InvalidDataException(
                        "File content exceeds its bounded resource limit.");

                algorithm.TransformBlock(buffer, 0, count, buffer, 0);
            }

            algorithm.TransformFinalBlock(Array.Empty<byte>(), 0, 0);

            return ContentIdentity.Hex(algorithm.Hash!);
        }

        internal static void Replace(string root, string target, byte[] content, string? expected, int maximum,
            CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            Check(root, target);

            if (content.Length > maximum)
                throw new InvalidDataException(
                    "File content exceeds its bounded resource limit.");
            if (Hash(target, maximum, cancellation) != expected)
                throw new IOException(
                    "Files changed before commit; operation stopped.");

            var directory = Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(directory);
            Check(root, target);
            var temporary = Path.Combine(directory, ".gamestudio-" + Guid.NewGuid().ToString("N") + ".tmp");

            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(content, 0, content.Length);
                    // Derived text is rebuilt from game.html and verified before use. All authoritative writes
                    // and the export completion marker still require a durable flush before replacement.
                    stream.Flush(flushToDisk: true);
                }

                cancellation.ThrowIfCancellationRequested();
                Check(root, target);

                if (Hash(target, maximum, cancellation) != expected)
                    throw new IOException(
                        "Files changed before atomic replacement; operation stopped.");

                if (File.Exists(target))
                    File.Replace(temporary, target, null);
                else
                    File.Move(temporary, target);

                if (Hash(target, maximum, CancellationToken.None) != ContentIdentity.Hash(content))
                    throw new IOException(
                        "Atomic replacement verification failed. Inspect the destination before retrying.");
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    Check(root, temporary);
                    File.Delete(temporary);
                }
            }
        }
    }
}
