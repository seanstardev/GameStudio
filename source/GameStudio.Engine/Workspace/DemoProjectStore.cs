using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    // Demo inputs are immutable starting points; publication uses the ordinary project provisioner.
    /// <summary>Lists supplied demos and creates independent editable games from them.</summary>
    public sealed class DemoProjectStore
    {
        private readonly string _workspace;

        public DemoProjectStore(string workspace)
        {
            if (string.IsNullOrWhiteSpace(workspace))
                throw new ArgumentException(
                    "A workspace is required.", nameof(workspace));

            _workspace = Path.GetFullPath(workspace);
        }

        public Task<IReadOnlyList<DemoGameDto>> ListAsync(CancellationToken cancellation = default)
        {
            return Task.Run<IReadOnlyList<DemoGameDto>>(() =>
            {
                var paths = new CheckpointTransaction(_workspace);
                var folder = paths.PathFor("demos");
                var result = new List<DemoGameDto>();
                if (Directory.Exists(folder) == false)
                    return result.AsReadOnly();

                foreach (var directory in Directory.GetDirectories(folder).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    cancellation.ThrowIfCancellationRequested();

                    try
                    {
                        var name = Path.GetFileName(directory);
                        ProjectNamePolicy.Validate(name);
                        var game = Read(name, cancellation);
                        var file = new FileInfo(paths.PathFor("demos/" + name + "/game.html"));
                        var snap = paths.PathFor("demos/" + name + "/snap.png");
                        byte[]? preview = null;
                        if (File.Exists(snap) && new FileInfo(snap).Length <= ContainerCodec.MaximumBytes)
                        {
                            var bytes = File.ReadAllBytes(snap);
                            if (ProjectPreviewStore.IsPng(bytes))
                                preview = bytes;
                        }
                        result.Add(new DemoGameDto(name, ContentIdentity.Hash(game), game.Length,
                            file.CreationTimeUtc, file.LastWriteTimeUtc, preview));
                    }
                    catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or PatchRejectedException)
                    {
                        // A missing, linked or invalid disk entry is not a usable starting point.
                    }
                }

                return result.AsReadOnly();
            }, cancellation);
        }

        public Task<WorkspaceMutationResultDto> CreateAsync(DemoGameDto demo, string name,
            IProgress<string>? progress = null, CancellationToken cancellation = default)
        {
            if (demo == null)
                throw new ArgumentNullException(nameof(demo));

            ProjectNamePolicy.Validate(name);

            return Task.Run(async () =>
            {
                progress?.Report("Preparing demo…");
                var game = Read(demo.Name, cancellation);
                if (ContentIdentity.Hash(game) != demo.Hash)
                    throw new IOException(
                        "The demo changed. Select it again before creating a game.");

                var files = new Dictionary<string, byte[]>();
                var preview = demo.CopyPreview();
                if (preview != null)
                    files.Add("snap.png", preview);

                var seed = new ProjectCreationSeed(_workspace, _workspace,
                    Array.Empty<ProjectSeedFileDto>(), progress, files);

                var storage = new FileWorkspaceStorage(_workspace);

                return await new ProjectProvisioner(storage, new EngineIdentitySource())
                    .CreateAsync(name, game, cancellation, seed).ConfigureAwait(false);
            }, cancellation);
        }

        private byte[] Read(string name, CancellationToken cancellation)
        {
            ProjectNamePolicy.Validate(name);
            var paths = new CheckpointTransaction(_workspace);
            var path = paths.PathFor("demos/" + name + "/game.html");
            if (new FileInfo(path).Length > ContainerCodec.MaximumBytes)
                throw new InvalidDataException(
                    "The demo exceeds the game size limit.");

            var bytes = File.ReadAllBytes(path);
            WorkspaceRules.ValidateGame(bytes, cancellation);

            return bytes;
        }
    }
}
