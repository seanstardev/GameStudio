using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace GameStudio.History
{
    /// <summary>Implements leased journal reads, replacements and deletions on disk.</summary>
    internal sealed class HistoryFileLease : IHistoryLease
    {
        public string GameId { get; }

        private readonly string _root;
        private readonly FileStream _handle;
        private bool _disposed;

        internal HistoryFileLease(string root, FileStream handle, string gameId)
        {
            GameId = HistoryIdentity.Identifier(gameId, nameof(gameId));

            _root = root
                ?? throw new ArgumentNullException(nameof(root));

            _handle = handle
                ?? throw new ArgumentNullException(nameof(handle));
        }

        public Stream? OpenRead(string path)
        {
            var target = Resolve(path);

            if (File.Exists(target) == false)
                return null;

            var stream = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);

            if (stream.Length > Maximum(path))
            {
                stream.Dispose();

                throw new InvalidDataException(
                    "History resource exceeds its limit.");
            }

            return stream;
        }

        public IReadOnlyList<string> ListChanges()
        {
            CheckDisposed();
            var directory = Path.Combine(_root, "state");
            HistoryPath.Check(_root, directory);

            if (Directory.Exists(directory) == false)
                return Array.Empty<string>();

            var files = FolderHistory.Directories.SelectMany(folder =>
                {
                    var absolute = Path.Combine(_root, folder.Replace('/', Path.DirectorySeparatorChar));
                    HistoryPath.Check(_root, absolute);
                    return Directory.Exists(absolute)
                        ? Directory.EnumerateFiles(absolute)
                        : Array.Empty<string>();
                })
                .Where(file => Regex.IsMatch(Path.GetFileName(file), "\\.xml\\.[0-9a-f]{32}\\.tmp$") == false)
                .Select(file => file.Substring(_root.TrimEnd(Path.DirectorySeparatorChar).Length + 1).Replace(Path.DirectorySeparatorChar, '/'))
                .OrderBy(file => file, StringComparer.Ordinal).ToArray();

            foreach (var file in files)
                Resolve(file);

            return Array.AsReadOnly(files);
        }

        public void Replace(string path, byte[] bytes, string? expectedSha256)
        {
            if (bytes == null)
                throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length > Maximum(path))
                throw new InvalidDataException(
                    "History output exceeds its limit.");

            var target = Resolve(path);
            VerifyCurrent(path, expectedSha256);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                HistoryPath.Check(_root, temporary);
                HistoryFileStorage.WriteNew(temporary, bytes);
                Resolve(path);
                VerifyCurrent(path, expectedSha256);

                if (File.Exists(target))
                    File.Replace(temporary, target, null);
                else
                    File.Move(temporary, target);

                VerifyCurrent(path, HistoryIdentity.Sha256(bytes));
            }
            finally
            {
                HistoryPath.Check(_root, temporary);

                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        public void Delete(string path, string expectedSha256)
        {
            if (path == null)
                throw new ArgumentNullException(nameof(path));
            if (expectedSha256 == null)
                throw new ArgumentNullException(nameof(expectedSha256));
            if (path != "state/transition.xml" && path != "state/stage.xml"
                && path.StartsWith("state/applied/", StringComparison.Ordinal) == false
                && path.StartsWith("state/redo/", StringComparison.Ordinal) == false)
                throw new UnauthorizedAccessException(
                    "Only scoped history records and recovery evidence may be deleted.");

            var target = Resolve(path);
            VerifyCurrent(path, expectedSha256);
            File.Delete(target);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _handle.Dispose();
        }

        private void VerifyCurrent(string path, string? expected)
        {
            using var stream = OpenRead(path);
            string? hash = null;

            if (stream != null)
            {
                using var output = new LimitedMemoryStream(Maximum(path));
                stream.CopyTo(output);
                hash = HistoryIdentity.Sha256(output.ToArray());
            }

            if (hash != expected)
                throw new IOException(
                    "History resource changed before publication: " + path);
        }

        private string Resolve(string path)
        {
            CheckDisposed();
            HistoryPath.Validate(path);
            var target = Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar));
            HistoryPath.Check(_root, target);

            return target;
        }

        private static int Maximum(string path)
        {
            HistoryPath.Validate(path);

            return (path == "game.html" || path == "state/base.html")
                ? HistoryLimits.ImageBytes
                : HistoryLimits.XmlBytes;
        }

        private void CheckDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(HistoryFileLease));
        }
    }
}
