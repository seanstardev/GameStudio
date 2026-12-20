using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Inspects a source game and creates an independent project from the chosen copy options.</summary>
    public sealed class ProjectCopyStore
    {
        private readonly string _workspace;
        private readonly FileWorkspaceStorage _storage;

        public ProjectCopyStore(string workspace)
        {
            if (workspace == null)
                throw new ArgumentNullException(nameof(workspace));
            if (string.IsNullOrWhiteSpace(workspace))
                throw new ArgumentException(
                    "An authorised workspace directory is required.", nameof(workspace));
            _workspace = Path.GetFullPath(workspace);
            _storage = new FileWorkspaceStorage(_workspace);
        }

        public Task<ProjectCopySourceDto> InspectAsync(string name, CancellationToken cancellation = default)
        {
            ProjectNamePolicy.Validate(name);

            return Task.Run(async () =>
            {
                var entry = await WorkspaceRules.FindAsync(_storage, name, cancellation).ConfigureAwait(false);
                var lease = await _storage.AcquireProjectLeaseAsync(entry.Name, true, cancellation).ConfigureAwait(false);

                try
                {
                    var paths = Source(entry.Name);
                    var game = await ReadGameAsync(entry.Name, paths, cancellation).ConfigureAwait(false);
                    var entries = await _storage.ListAsync(cancellation).ConfigureAwait(false);

                    return new ProjectCopySourceDto(entry.Name, ContentIdentity.Hash(game),
                        ProjectNamePolicy.SuggestCopyName(entry.Name, entries.Select(item => item.Name)),
                        ProgressFiles(paths).Any());
                }
                finally
                {
                    lease.Dispose();

                    await lease.Completion.ConfigureAwait(false);
                }
            }, cancellation);
        }

        public Task<WorkspaceMutationResultDto> CreateAsync(ProjectCopyRequestDto request, IProgress<string>? progress = null, CancellationToken cancellation = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            ProjectNamePolicy.Validate(request.Source.Name);
            ProjectNamePolicy.Validate(request.Name);

            return Task.Run(async () =>
            {
                progress?.Report("Preparing base game…");
                var entry = await WorkspaceRules.FindAsync(_storage, request.Source.Name, cancellation).ConfigureAwait(false);
                var lease = await _storage.AcquireProjectLeaseAsync(entry.Name, true, cancellation).ConfigureAwait(false);

                try
                {
                    var paths = Source(entry.Name);
                    var game = await ReadGameAsync(entry.Name, paths, cancellation).ConfigureAwait(false);
                    if (ContentIdentity.Hash(game) != request.Source.SourceHash)
                        throw new IOException(
                            "The base game changed. Select it again before creating your new game.");
                    var files = new List<ProjectSeedFileDto>();
                    if (request.IncludeSavedProgress)
                    {
                        foreach (var path in ProgressFiles(paths))
                            files.Add(Describe(paths, path, ProjectResourcePolicy.MaximumBytes(path), cancellation));
                    }
                    if (File.Exists(paths.PathFor("snap.png")))
                    {
                        var png = await _storage.ProjectStorage(entry.Name).ReadAsync("snap.png", cancellation).ConfigureAwait(false);
                        if (png != null && ProjectPreviewStore.IsPng(png))
                            files.Add(new ProjectSeedFileDto("snap.png", "snap.png", ContentIdentity.Hash(png), png.Length));
                    }
                    progress?.Report("Preparing resources…");
                    foreach (var path in Files(paths, "resource"))
                        files.Add(Describe(paths, path, (int)ResourceLibraryStore.MaximumFileBytes, cancellation));
                    var seed = new ProjectCreationSeed(Path.Combine(_workspace, "games", entry.Name), _workspace, files, progress);
                    var provisioner = new ProjectProvisioner(_storage, new EngineIdentitySource());

                    return await provisioner.CreateAsync(request.Name, game, cancellation, seed).ConfigureAwait(false);
                }
                finally
                {
                    lease.Dispose();

                    await lease.Completion.ConfigureAwait(false);
                }
            }, cancellation);
        }

        private CheckpointTransaction Source(string name)
            => new CheckpointTransaction(Path.Combine(_workspace, "games", name));

        private async Task<byte[]> ReadGameAsync(string name, CheckpointTransaction paths, CancellationToken cancellation)
        {
            if (File.Exists(paths.PathFor("state/stage.xml")) || File.Exists(paths.PathFor("state/transition.xml"))
                || File.Exists(paths.PathFor(".checkpoint-operation/transaction.xml")))
                throw new IOException(
                    "Open and close the base game to finish its interrupted operation before using it.");

            var game = await _storage.ReadGameAsync(name, cancellation).ConfigureAwait(false)
                ?? throw new FileNotFoundException(
                    "The base game is no longer available.");

            WorkspaceRules.ValidateGame(game, cancellation);

            return game;
        }

        private static IEnumerable<string> ProgressFiles(CheckpointTransaction paths)
        {
            var folder = paths.PathFor("user");
            if (Directory.Exists(folder) == false)
                yield break;
            foreach (var file in Directory.GetFiles(folder, "*.json"))
            {
                var path = "user/" + Path.GetFileName(file);
                ProjectResourcePolicy.ValidateFile(path);
                var full = paths.PathFor(path);
                if (new FileInfo(full).Length > 0)
                    yield return path;
            }
        }

        private static IEnumerable<string> Files(CheckpointTransaction paths, string folder)
        {
            var full = paths.PathFor(folder);
            if (Directory.Exists(full) == false)
                yield break;
            foreach (var file in Directory.GetFileSystemEntries(full))
            {
                var path = folder + "/" + Path.GetFileName(file);
                paths.PathFor(path);
                if (Directory.Exists(file))
                {
                    foreach (var child in Files(paths, path))
                        yield return child;
                }
                else
                {
                    yield return path;
                }
            }
        }

        private static ProjectSeedFileDto Describe(CheckpointTransaction paths, string path, int maximum, CancellationToken cancellation)
        {
            var file = paths.PathFor(path);

            var hash = AtomicFileIO.Hash(file, maximum, cancellation)
                ?? throw new IOException(
                    "A base-game file disappeared. Select the game again.");

            return new ProjectSeedFileDto(path, path, hash, new FileInfo(file).Length);
        }
    }
}
