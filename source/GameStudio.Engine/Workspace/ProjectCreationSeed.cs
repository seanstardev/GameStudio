using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace GameStudio.Engine
{
    // Extra starting files are verified before the ordinary new-game directory publication.
    /// <summary>Supplies the initial files used when provisioning a project.</summary>
    internal sealed class ProjectCreationSeed
    {
        private readonly string _sourceRoot;
        private readonly string _workspace;
        private readonly ProjectSeedFileDto[] _files;
        private readonly List<ProjectSeedFileDto> _written = new();
        private readonly Dictionary<string, byte[]> _generated;
        private readonly IProgress<string>? _progress;
        private string? _phase;

        internal ProjectCreationSeed(string sourceRoot, string workspace, IEnumerable<ProjectSeedFileDto> files, IProgress<string>? progress,
            IReadOnlyDictionary<string, byte[]>? generated = null)
        {
            _sourceRoot = sourceRoot
                ?? throw new ArgumentNullException(nameof(sourceRoot));

            _workspace = workspace
                ?? throw new ArgumentNullException(nameof(workspace));

            _files = (files
                ?? throw new ArgumentNullException(nameof(files))).ToArray();

            _progress = progress;

            _generated = generated == null
                ? new Dictionary<string, byte[]>()
                : generated.ToDictionary(item => item.Key, item => item.Value.ToArray());
        }

        internal void Write(string staging, CancellationToken cancellation)
        {
            var sourcePaths = new CheckpointTransaction(_sourceRoot);
            var targetPaths = Target(staging);
            foreach (var item in _generated)
            {
                cancellation.ThrowIfCancellationRequested();
                _written.Add(new ProjectSeedFileDto(item.Key, item.Key, ContentIdentity.Hash(item.Value), item.Value.Length));
                AtomicFileIO.Replace(_workspace, targetPaths.PathFor(item.Key), item.Value, null, Maximum(item.Key), cancellation);
            }
            foreach (var file in _files)
            {
                cancellation.ThrowIfCancellationRequested();
                Report(file.Target.StartsWith("resource/", StringComparison.Ordinal)
                    ? "Copying resources…"
                    : "Copying saved game data…");

                var source = sourcePaths.PathFor(file.Source);
                var maximum = Maximum(file.Target);
                if (new FileInfo(source).Length > maximum)
                    throw new InvalidDataException(
                        "A starting file exceeds its resource limit.");
                var bytes = File.ReadAllBytes(source);
                if (bytes.LongLength != file.Bytes || ContentIdentity.Hash(bytes) != file.Hash)
                    throw new IOException(
                        "A source file changed while creating the new game. Try again.");

                // Register before the atomic write so cleanup also handles an acknowledged write failure.
                _written.Add(file);
                AtomicFileIO.Replace(_workspace, targetPaths.PathFor(file.Target), bytes, null, maximum, cancellation);
            }
            Report("Verifying new game…");
        }

        internal bool Matches(string name)
        {
            var target = Target(name);
            foreach (var file in _files)
            {
                var path = target.PathFor(file.Target);
                if (File.Exists(path) == false || new FileInfo(path).Length != file.Bytes
                    || AtomicFileIO.Hash(path, Maximum(file.Target), CancellationToken.None) != file.Hash)
                    return false;
            }

            var expected = new HashSet<string>(_files.Select(file => file.Target), StringComparer.OrdinalIgnoreCase)
            {
                "game.html", "state/base.html"
            };

            foreach (var item in _generated)
            {
                expected.Add(item.Key);
                var path = target.PathFor(item.Key);
                if (File.Exists(path) == false || AtomicFileIO.Hash(path, Maximum(item.Key), CancellationToken.None) != ContentIdentity.Hash(item.Value))
                    return false;
            }

            var actual = Inventory(target, "").ToArray();

            return actual.Length == expected.Count && actual.All(expected.Contains);
        }

        private static IEnumerable<string> Inventory(CheckpointTransaction paths, string relative)
        {
            var directory = relative.Length == 0
                ? Path.GetDirectoryName(paths.PathFor("game.html"))!
                : paths.PathFor(relative);

            foreach (var item in Directory.GetFileSystemEntries(directory))
            {
                var child = relative.Length == 0
                    ? Path.GetFileName(item)
                    : relative + "/" + Path.GetFileName(item);

                paths.PathFor(child);
                if (Directory.Exists(item))
                {
                    foreach (var file in Inventory(paths, child))
                        yield return file;
                }
                else
                {
                    yield return child;
                }
            }
        }

        internal void Clear(string staging)
        {
            var target = Target(staging);
            var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in _written)
            {
                var path = target.PathFor(file.Target);
                if (File.Exists(path))
                {
                    if (AtomicFileIO.Hash(path, Maximum(file.Target), CancellationToken.None) != file.Hash)
                        throw new IOException(
                            "Staged data changed; it was retained for recovery: " + file.Target);
                    File.Delete(path);
                }
                var parent = file.Target.LastIndexOf('/');
                var relative = file.Target;
                while (parent >= 0)
                {
                    relative = relative.Substring(0, parent);
                    directories.Add(relative);
                    parent = relative.LastIndexOf('/');
                }
            }
            foreach (var relative in directories.OrderByDescending(path => path.Length))
            {
                var path = target.PathFor(relative);
                if (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any() == false)
                    Directory.Delete(path);
            }
        }

        private void Report(string phase)
        {
            if (_phase == phase)
                return;
            _phase = phase;
            _progress?.Report(phase);
        }

        private CheckpointTransaction Target(string name)
        {
            ProjectNamePolicy.ValidateEntry(name);
            var path = Path.Combine(_workspace, "games", name);
            AtomicFileIO.Check(_workspace, path);

            return new CheckpointTransaction(path);
        }

        private static int Maximum(string path)
            => path.StartsWith("resource/", StringComparison.Ordinal)
                ? (int)ResourceLibraryStore.MaximumFileBytes
                : ProjectResourcePolicy.MaximumBytes(path);
    }
}
