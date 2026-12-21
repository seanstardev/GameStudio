using System;
using System.IO;

namespace GameStudio.App
{
    /// <summary>Checks the chosen HTML destination before exporting a game from Studio.</summary>
    internal static class GamePublisher
    {
        public static void Write(string workspace, ProjectSourceDto source, string destination)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workspace);
            ArgumentNullException.ThrowIfNull(source);
            ArgumentException.ThrowIfNullOrWhiteSpace(destination);
            var root = Path.GetFullPath(workspace);
            var target = Path.GetFullPath(destination);
            var extension = Path.GetExtension(target);

            if (extension.Equals(".html", StringComparison.OrdinalIgnoreCase) == false
                && extension.Equals(".htm", StringComparison.OrdinalIgnoreCase) == false)
                throw new ArgumentException(
                    "Choose an HTML file ending in .html or .htm.", nameof(destination));

            var projects = Path.TrimEndingDirectorySeparator(Path.Combine(root, "Workspace")) + Path.DirectorySeparatorChar;
            var data = Path.TrimEndingDirectorySeparator(StudioRuntime.Create(root).Folders.Data) + Path.DirectorySeparatorChar;

            if (target.StartsWith(data, StringComparison.OrdinalIgnoreCase)
                || target.StartsWith(projects, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "Choose an export location outside the game's working project and Studio shell.");

            var directory = Path.GetDirectoryName(target)
                ?? throw new ArgumentException(
                    "Choose a valid export folder.", nameof(destination));

            var temporary = Path.Combine(directory, ".gamestudio-publish-" + Guid.NewGuid().ToString("N") + ".tmp");

            try
            {
                File.WriteAllBytes(temporary, GameStudio.Engine.ContainerCodec.Publish(source.CopyHtml()));
                File.Move(temporary, target, true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }
}
