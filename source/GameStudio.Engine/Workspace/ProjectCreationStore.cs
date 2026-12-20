using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Core.Response;

namespace GameStudio.Engine
{
    /// <summary>Creates a project from a template in the selected workspace.</summary>
    public sealed class ProjectCreationStore
    {
        private readonly string _workspace;

        public ProjectCreationStore(string workspace)
        {
            if (string.IsNullOrWhiteSpace(workspace))
                throw new ArgumentException(
                    "A workspace is required.", nameof(workspace));

            _workspace = Path.GetFullPath(workspace);
        }

        public Task<WorkspaceMutationResultDto> CreateAsync(string name, byte[] template, ResourceBundleDto? prototype = null,
            IProgress<string>? progress = null, CancellationToken cancellation = default)
        {
            ProjectNamePolicy.Validate(name);
            if (template == null)
                throw new ArgumentNullException(nameof(template));
            var owned = template.ToArray();

            return Task.Run(async () =>
            {
                var files = new List<ProjectSeedFileDto>();
                var generated = new Dictionary<string, byte[]>();
                var sourceRoot = _workspace;
                var creation = new ProjectCreationDto("empty");
                if (prototype != null)
                {
                    ResourceLibraryStore.ValidateName(prototype.Name);
                    sourceRoot = prototype.Directory;

                    var expected = prototype.Scope == "Global"
                        ? Path.Combine(_workspace, "resource", prototype.Name)
                        : prototype.Scope == "Unsaved"
                            ? Path.Combine(_workspace, "temp", "resource-staging", prototype.Id)
                            : throw new InvalidDataException("Choose a global resource or an imported HTML file.");

                    if (string.Equals(Path.GetFullPath(sourceRoot), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase) == false)
                        throw new UnauthorizedAccessException(
                            "The prototype is outside its resource library.");
                    AtomicFileIO.Check(_workspace, sourceRoot);
                    var paths = new CheckpointTransaction(sourceRoot);
                    var metadataPath = paths.PathFor(".resource.json");
                    if (new FileInfo(metadataPath).Length > 65536)
                        throw new InvalidDataException(
                            "Resource metadata exceeds its limit.");

                    var metadata = JsonNode.Parse(File.ReadAllText(metadataPath)) as JsonObject
                        ?? throw new InvalidDataException("Invalid prototype metadata.");

                    if (metadata["id"]?.GetValue<string>() != prototype.Id || prototype.Files.Count == 0 || prototype.Files.Count > 16
                        || prototype.Files.Any(file => file.MediaType == "text/html") == false)
                        throw new InvalidDataException(
                            "The selected HTML resource changed. Select it again.");
                    var listed = metadata["files"]?.AsArray().Select(item => item!.GetValue<string>()).ToArray();
                    if (listed == null || listed.SequenceEqual(prototype.Files.Select(file => file.Name)) == false)
                        throw new InvalidDataException(
                            "The prototype file inventory changed. Select it again.");
                    if (prototype.Files.Sum(file => file.Bytes) > ResourceLibraryStore.MaximumBundleBytes)
                        throw new InvalidDataException(
                            "The prototype exceeds its bundle limit.");
                    var resourceId = "resource-" + Guid.NewGuid().ToString("N");

                    creation = new ProjectCreationDto(prototype.Scope == "Global"
                        ? "resource"
                        : "import", resourceId);

                    var prefix = "resource/" + prototype.Name + "/";
                    foreach (var file in prototype.Files)
                    {
                        ResourceResponse.ValidateFilename(file.Name);
                        Describe(file.Name, file.Bytes);
                    }
                    foreach (var sidecar in new[] { ".snap.png", ".icon.png" })
                    {
                        var path = paths.PathFor(sidecar);
                        if (File.Exists(path))
                            Describe(sidecar, new FileInfo(path).Length);
                    }
                    metadata["id"] = resourceId;
                    generated.Add(prefix + ".resource.json", Encoding.UTF8.GetBytes(metadata.ToJsonString()));

                    void Describe(string relative, long bytes)
                    {
                        var path = paths.PathFor(relative);

                        var hash = AtomicFileIO.Hash(path, (int)ResourceLibraryStore.MaximumFileBytes, cancellation)
                            ?? throw new FileNotFoundException("A prototype file disappeared.");

                        if (new FileInfo(path).Length != bytes)
                            throw new IOException(
                                "A prototype file changed. Select it again.");
                        files.Add(new ProjectSeedFileDto(relative, prefix + relative, hash, bytes));
                    }
                }
                generated.Add("studio/studio-state.xml", creation.InitialState());
                var seed = new ProjectCreationSeed(sourceRoot, _workspace, files, progress, generated);
                var storage = new FileWorkspaceStorage(_workspace);

                return await new ProjectProvisioner(storage, new EngineIdentitySource()).CreateAsync(name, owned, cancellation, seed).ConfigureAwait(false);
            }, cancellation);
        }
    }
}
