using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace GameStudio.App
{
    /// <summary>Translates Studio root paths and open-game choices into Engine workspace operations.</summary>
    internal static class NativeWorkspaceAdapter
    {
        public static void ValidateName(string name)
            => GameStudio.Engine.ProjectNamePolicy.Validate(name);

        public static string GameFolder(string root, string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(root);
            ValidateName(name);
            RejectLink(root);
            var projects = Path.Combine(Path.GetFullPath(root), "Workspace", "games");
            RejectLink(projects);
            var folder = Path.Combine(projects, name);
            RejectLink(folder);
            RejectLink(Path.Combine(folder, "game.html"));

            return folder;
        }

        // Catalogue reads wait for Engine I/O. Call them on a worker, outside the UI dispatcher.
        public static string[] List(string root)
            => Entries(root, true).Select(entry => entry.Name).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();

        private static IEnumerable<GameStudio.Engine.WorkspaceEntryDto> Entries(string root, bool includeMissing)
        {
            var catalog = new GameStudio.Engine.ProjectWorkspace(Path.Combine(root, "Workspace")).ListAsync().GetAwaiter().GetResult();
            if (includeMissing == false)
                return catalog.Projects;

            // A missing HTML file is recoverable only when local state gives Studio something to inspect.
            return catalog.Projects.Concat(catalog.OtherEntries.Where(entry =>
                entry.Kind == GameStudio.Engine.WorkspaceEntryKindEnum.MissingGame
                && (File.Exists(Path.Combine(GameFolder(root, entry.Name), "state", "base.html"))
                    || File.Exists(Path.Combine(GameFolder(root, entry.Name), ".checkpoint-operation", "transaction.xml")))));
        }

        public static void Create(string root, string name)
        {
            ValidateName(name);
            RejectLink(root);
            var template = StudioRuntime.Create(root).ReadBytes("Template/game-template.html");
            new GameStudio.Engine.ProjectCreationStore(Path.Combine(root, "Workspace")).CreateAsync(name, template).GetAwaiter().GetResult();
        }

        public static IReadOnlyList<ProjectInfoDto> Describe(string root)
            => DescribeForOpen(root, false);

        /// <summary>Builds chooser entries with local previews. Recovery scans can include missing games with surviving evidence.</summary>
        public static IReadOnlyList<ProjectInfoDto> DescribeForOpen(string root, bool includeMissing)
            => Entries(root, includeMissing)
                .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .Select(entry =>
                {
                    var preview = ReadPreview(root, entry.Name);

                    return new ProjectInfoDto(entry.Name, entry.CreatedAt?.UtcDateTime
                        ?? DateTime.MinValue, entry.ModifiedAt?.UtcDateTime
                        ?? DateTime.MinValue, entry.GameBytes
                        ?? 0, preview.Bytes)
                    {
                        PreviewModifiedAt = preview.ModifiedAt
                    };
                }).ToArray();

        private static (byte[]? Bytes, DateTime? ModifiedAt) ReadPreview(string root, string name)
        {
            try
            {
                var storage = new GameStudio.Engine.FileProjectStorage(GameFolder(root, name));
                var bytes = new GameStudio.Engine.ProjectPreviewStore(storage).ReadAsync().GetAwaiter().GetResult();
                if (bytes == null)
                    return default;

                var info = storage.InspectAsync("snap.png").GetAwaiter().GetResult();

                return (bytes, info?.ModifiedAt.UtcDateTime);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                new AppLog(Path.Combine(root, "Workspace")).RecordErrorAsync("game-preview", error, projectName: name).GetAwaiter().GetResult();

                return default;
            }
        }

        public static ProjectDeletionInfoDto DescribeDeletion(string root, string name)
        {
            var folder = GameFolder(root, name);
            var game = Path.Combine(folder, "game.html");
            var checkpoints = Path.Combine(folder, "checkpoint");
            RejectLink(checkpoints);
            if (new FileInfo(game).Length > GameStudio.Engine.ContainerCodec.MaximumBytes)
                throw new IOException(
                    "The game exceeds its size limit.");

            var count = Directory.Exists(checkpoints)
                ? Directory.GetDirectories(checkpoints).Length
                : 0;

            RejectLink(Path.Combine(folder, "state"));
            RejectLink(Path.Combine(folder, "studio"));

            var hasHistory = HasFiles(Path.Combine(folder, "state", "applied"), "*.xml")
                || HasFiles(Path.Combine(folder, "state", "redo"), "*.xml");

            return new ProjectDeletionInfoDto(name, GameStudio.Engine.ContentIdentity.Hash(File.ReadAllBytes(game)), count,
                hasHistory, HasFiles(Path.Combine(folder, "user"), "*.json"), HasResources(folder), HasPrompts(folder));
        }

        public static System.Threading.Tasks.Task<GameStudio.Engine.WorkspaceMutationResultDto> DeleteAsync(string root, ProjectDeletionInfoDto target)
        {
            ArgumentNullException.ThrowIfNull(target);
            GameFolder(root, target.Name);

            var storage = new GameStudio.Engine.FileWorkspaceStorage(Path.Combine(root, "Workspace"), new GameStudio.Platform.DesktopRecycleBin());

            return new GameStudio.Engine.ProjectWorkspace(storage, new GameStudio.Engine.EngineIdentitySource())
                .DeleteAsync(target.Name, target.SourceHash, target.CheckpointCount);
        }

        public static System.Threading.Tasks.Task<GameStudio.Engine.WorkspaceMutationResultDto> DeletePermanentlyAsync(string root, ProjectDeletionInfoDto target)
        {
            ArgumentNullException.ThrowIfNull(target);
            GameFolder(root, target.Name);

            return new GameStudio.Engine.ProjectWorkspace(Path.Combine(root, "Workspace"))
                .DeletePermanentlyAsync(target.Name, target.SourceHash, target.CheckpointCount);
        }

        public static void Rename(string root, string currentName, string newName)
        {
            new GameStudio.Engine.ProjectWorkspace(Path.Combine(root, "Workspace")).RenameAsync(currentName, newName).GetAwaiter().GetResult();
        }

        private static bool IsGame(string root, string name)
        {
            try
            {
                return File.Exists(Path.Combine(GameFolder(root, name), "game.html"));
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static bool HasFiles(string folder, string pattern)
        {
            RejectLink(folder);
            if (Directory.Exists(folder) == false)
                return false;
            foreach (var file in Directory.EnumerateFiles(folder, pattern))
            {
                RejectLink(file);
                if (new FileInfo(file).Length > 0)
                    return true;
            }

            return false;
        }

        private static bool HasResources(string folder)
        {
            var library = Path.Combine(folder, "resource");
            RejectLink(library);
            if (Directory.Exists(library) == false)
                return false;
            foreach (var bundle in Directory.EnumerateDirectories(library))
            {
                RejectLink(bundle);
                var metadata = Path.Combine(bundle, ".resource.json");
                RejectLink(metadata);
                if (File.Exists(metadata))
                    return true;
            }

            return false;
        }

        private static bool HasPrompts(string folder)
        {
            var file = Path.Combine(folder, "studio", "prompts.xml");
            RejectLink(file);
            if (File.Exists(file) == false)
                return false;

            using var reader = XmlReader.Create(file, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                IgnoreWhitespace = true, MaxCharactersInDocument = 4 * 1024 * 1024
            });

            try
            {
                var root = XDocument.Load(reader).Root;

                return root?.Elements().Where(section => section.Name == "Recent" || section.Name == "Saved" || section.Name == "PhraseBook")
                    .Elements().Any(entry => string.IsNullOrWhiteSpace(entry.Value) == false) == true;
            }
            catch (XmlException)
            {
                // The prompt file is present; damaged metadata must not prevent deleting its game.
                return new FileInfo(file).Length > 0;
            }
        }

        private static void RejectLink(string path)
        {
            if ((File.Exists(path) || Directory.Exists(path))
                && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException(
                    "Project paths cannot contain symbolic links or junctions.");
        }
    }
}
