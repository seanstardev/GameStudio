using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Inspects a standalone HTML game and creates a new workspace project from it.</summary>
    public sealed class PublishedGameImport
    {
        private readonly byte[] _html;

        public string Name { get; }

        private PublishedGameImport(byte[] html, string name)
        {
            _html = html;
            Name = name;
        }

        public static PublishedGameImport? Inspect(string filename, byte[] html, CancellationToken cancellation)
        {
            if (filename == null)
                throw new ArgumentNullException(nameof(filename));
            if (html == null)
                throw new ArgumentNullException(nameof(html));
            cancellation.ThrowIfCancellationRequested();

            // Route likely exports to the library even if their catalog is damaged.
            // Only the library can establish whether the file is a valid game.
            var text = Encoding.UTF8.GetString(html);
            if (text.IndexOf("id=\"gamestudio-bundle\"", StringComparison.OrdinalIgnoreCase) < 0
                && text.IndexOf("<!-- Standalone game and creation workspace.", StringComparison.Ordinal) < 0
                && text.IndexOf("data-gs-executable=\"bridge\"", StringComparison.Ordinal) < 0)
                return null;

            if (html.Length > ContainerCodec.MaximumBytes)
                throw new InvalidDataException(
                    "This Game Studio game exceeds the 64 MiB project limit.");

            var snapshot = (byte[])html.Clone();

            try
            {
                WorkspaceRules.ValidateGame(snapshot, cancellation);

                var name = SafeName(Path.GetFileNameWithoutExtension(filename))
                    ?? "Imported game";

                return new PublishedGameImport(snapshot, name);
            }
            catch (Exception error) when (error is InvalidDataException || error is DecoderFallbackException)
            {
                throw new InvalidDataException(
                    "This Game Studio game is damaged or uses an unsupported format. Choose another export.", error);
            }
        }

        public Task<WorkspaceMutationResultDto> CreateAsync(string workspace, string name, CancellationToken cancellation)
            => new ProjectWorkspace(workspace).CreateAsync(name, _html, cancellation);

        private static string? SafeName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return null;

            try
            {
                ProjectNamePolicy.Validate(name!);

                return name;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }
}
