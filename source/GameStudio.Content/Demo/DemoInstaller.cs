using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using static GameStudio.Content.ContentStore;

namespace GameStudio.Content
{
    /// <summary>Delivers packaged games and screenshots into the demo library. Editable copies belong to the games workspace.</summary>
    internal sealed class DemoInstaller
    {
        private readonly StudioFoldersDto _folders;
        private readonly ContentFileDto[] _files;
        private readonly Func<string, byte[]> _readDemo;

        internal DemoInstaller(StudioFoldersDto folders, IReadOnlyList<ContentFileDto> files, Func<string, byte[]> read)
        {
            _folders = folders
                ?? throw new ArgumentNullException(nameof(folders));

            _readDemo = read
                ?? throw new ArgumentNullException(nameof(read));

            if (files == null)
                throw new ArgumentNullException(nameof(files));

            _files = files.Select(file => file
                ?? throw new ArgumentException("A manifest entry is missing.", nameof(files)))
                .Where(file => file.Path.StartsWith("Demo/", StringComparison.Ordinal)).ToArray();
        }

        private string PackageHash
            => Hash(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", _files.Select(file => file.Path + ":" + file.Hash))));

        internal string Version
            => "pairs-v1-" + PackageHash;

        private string DemoRoot
            => Path.Combine(_folders.Workspace, "demos");

        private IEnumerable<IGrouping<string, ContentFileDto>> Pairs()
            => _files.GroupBy(file => file.Path.Split('/')[1], StringComparer.OrdinalIgnoreCase);

        /// <summary>Checks for absent demo folders without treating an occupied path as safe to replace.</summary>
        public bool HasMissingDemos()
        {
            Guard(DemoRoot);
            foreach (var pair in Pairs())
            {
                var target = Path.Combine(DemoRoot, pair.Key);
                Guard(target);
                if (Directory.Exists(target) == false && File.Exists(target) == false)
                    return true;
            }

            return false;
        }

        internal void Install(bool updateExisting, Func<byte[], string>? identity, Action<Action> withLease, CancellationToken cancellation)
        {
            if (withLease == null)
                throw new ArgumentNullException(nameof(withLease));

            withLease(() =>
            {
                cancellation.ThrowIfCancellationRequested();
                Guard(DemoRoot);
                Guard(_folders.Temp);
                Directory.CreateDirectory(DemoRoot);
            });

            foreach (var pair in Pairs())
            {
                cancellation.ThrowIfCancellationRequested();
                var target = Path.Combine(DemoRoot, pair.Key);
                var game = pair.Single(file => file.Path.EndsWith("/game.html", StringComparison.Ordinal));
                var snap = pair.Single(file => file.Path.EndsWith("/snap.png", StringComparison.Ordinal));
                if (pair.Count() != 2 || pair.Any(file => file.Path.Split('/').Length != 3))
                    throw new InvalidDataException("Invalid demo file pair.");

                var backup = Path.Combine(_folders.Temp, ".demo-previous-" + Hash(System.Text.Encoding.UTF8.GetBytes(pair.Key)));
                byte[]? current = null;
                string? previewHash = null;
                withLease(() =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    Guard(target);
                    Guard(backup);
                    RecoverPair(target, backup, game, snap);
                    if (File.Exists(target))
                        return;

                    if (Directory.Exists(target) == false)
                    {
                        PublishDemo(target, backup, false, ReadVerified(game), ReadVerified(snap), cancellation);

                        return;
                    }

                    if (updateExisting == false || OnlyPair(target) == false || Matches(target, game, snap))
                        return;

                    current = ReadLocal(target, "game.html");
                    previewHash = PreviewHash(target);
                });

                // The identity reader may call WebView2. Neither the process gate nor the
                // filesystem lease may be held while waiting for that response.
                if (current == null || identity == null)
                    continue;

                var originalHash = Hash(current);
                var html = ReadVerified(game);
                var same = SameGame(current, html, identity);
                cancellation.ThrowIfCancellationRequested();
                if (Hash(html) != game.Hash)
                    throw new InvalidDataException("Demo validation changed the supplied game.");
                if (same == false)
                    continue;

                withLease(() =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    Guard(target);
                    Guard(backup);
                    // A different installer may have published or started a swap in the meantime.
                    if (Directory.Exists(backup) || Directory.Exists(target) == false || OnlyPair(target) == false
                        || ReadLocal(target, "game.html") is not byte[] latest || Hash(latest) != originalHash
                        || PreviewHash(target) != previewHash)
                        return;

                    PublishDemo(target, backup, true, html, ReadVerified(snap), cancellation);
                });
            }
        }

        private static string? PreviewHash(string target)
            => ReadLocal(target, "snap.png") is byte[] bytes
                ? Hash(bytes)
                : null;

        private static void RecoverPair(string target, string backup, ContentFileDto game, ContentFileDto snap)
        {
            // A process may have stopped between the two directory renames.
            if (Directory.Exists(backup))
            {
                if (Directory.Exists(target) == false)
                    Directory.Move(backup, target);
                else if (Matches(target, game, snap))
                    RemovePair(backup);
                else
                    throw new IOException("A previous demo replacement needs recovery.");
            }
        }

        private static bool SameGame(byte[] current, byte[] incoming, Func<byte[], string> identity)
        {
            var expected = identity(incoming);

            try
            {
                return string.IsNullOrEmpty(expected) == false && identity(current) == expected;
            }
            catch (Exception error) when (error is InvalidDataException || error is ArgumentException)
            {
                // A foreign or unreadable file is never proof of ownership.
                return false;
            }
        }

        private byte[] ReadVerified(ContentFileDto file)
        {
            var bytes = _readDemo(file.Resource);
            if (Hash(bytes) != file.Hash)
                throw new InvalidDataException("The embedded demo does not match its manifest.");

            return bytes;
        }

        private static byte[]? ReadLocal(string directory, string name)
        {
            var path = Path.Combine(directory, name);
            Guard(path);
            var info = new FileInfo(path);

            return info.Exists && info.Length <= MaximumBytes
                ? File.ReadAllBytes(path)
                : null;
        }

        private static bool Matches(string directory, ContentFileDto game, ContentFileDto snap)
            => ReadLocal(directory, "game.html") is byte[] html && Hash(html) == game.Hash
                && ReadLocal(directory, "snap.png") is byte[] png && Hash(png) == snap.Hash;

        private static bool OnlyPair(string directory)
        {
            foreach (var file in Directory.EnumerateFileSystemEntries(directory))
            {
                Guard(file);
                if (Path.GetFileName(file) is not ("game.html" or "snap.png") || Directory.Exists(file))
                    return false;
            }

            return true;
        }

        private static void RemovePair(string directory)
        {
            Guard(directory);
            if (!OnlyPair(directory))
                throw new IOException("Unexpected files in demo staging directory.");

            File.Delete(Path.Combine(directory, "game.html"));
            File.Delete(Path.Combine(directory, "snap.png"));
            Directory.Delete(directory);
        }

        private void PublishDemo(string target, string backup, bool existing, byte[] html, byte[] png, CancellationToken cancellation)
        {
            var staging = Path.Combine(_folders.Temp, ".demo-" + Guid.NewGuid().ToString("N"));
            Guard(staging);
            Directory.CreateDirectory(staging);

            try
            {
                WriteDemoFile(Path.Combine(staging, "game.html"), html);
                WriteDemoFile(Path.Combine(staging, "snap.png"), png);
                cancellation.ThrowIfCancellationRequested();
                Guard(target);
                if (existing)
                    Directory.Move(target, backup);

                try
                {
                    Directory.Move(staging, target);
                }
                catch
                {
                    if (existing && !Directory.Exists(target))
                        Directory.Move(backup, target);

                    throw;
                }

                if (existing)
                    RemovePair(backup);
            }
            finally
            {
                if (Directory.Exists(staging))
                    RemovePair(staging);
            }
        }

        private static void WriteDemoFile(string file, byte[] bytes)
        {
            using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(true);
        }
    }
}
