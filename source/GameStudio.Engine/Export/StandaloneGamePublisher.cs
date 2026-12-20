using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Publishes a standalone game while checking the identity of the destination content.</summary>
    public sealed class StandaloneGamePublisher
    {
        private readonly string _root;
        private readonly SemaphoreSlim _admission = new(1, 1);

        public StandaloneGamePublisher(string authorisedDirectory)
        {
            if (authorisedDirectory == null)
                throw new ArgumentNullException(nameof(authorisedDirectory));
            if (string.IsNullOrWhiteSpace(authorisedDirectory))
                throw new ArgumentException(
                    "An authorised output directory is required.", nameof(authorisedDirectory));

            _root = Path.GetFullPath(authorisedDirectory);

            if (Directory.Exists(_root) == false)
                throw new DirectoryNotFoundException(
                    "The output directory does not exist.");

            AtomicFileIO.Check(_root, Path.Combine(_root, "game.html"));
        }

        public Task<string?> ReadCurrentHashAsync(string filename, CancellationToken cancellation = default)
        {
            var target = Target(filename);
            var admission = _admission.WaitAsync(cancellation);

            return Task.Run(async () =>
            {
                await admission.ConfigureAwait(false);

                try
                {
                    AtomicFileIO.Check(_root, target);

                    return AtomicFileIO.Hash(target, ContainerCodec.MaximumBytes, cancellation);
                }
                finally
                {
                    _admission.Release();
                }
            });
        }

        public Task WriteAsync(string filename, ProjectSourceSnapshotDto source, string? expectedSha256, CancellationToken cancellation = default)
        {
            var target = Target(filename);

            if (source == null)
                throw new ArgumentNullException(nameof(source));

            var admission = _admission.WaitAsync(cancellation);

            return Task.Run(async () =>
            {
                await admission.ConfigureAwait(false);

                try
                {
                    AtomicFileIO.Replace(_root, target, source.CopyHtml(), expectedSha256, ContainerCodec.MaximumBytes, cancellation);
                }
                finally
                {
                    _admission.Release();
                }
            });
        }

        private string Target(string filename)
        {
            if (filename == null)
                throw new ArgumentNullException(nameof(filename));

            var extension = Path.GetExtension(filename);

            if (filename.Length == 0 || filename != filename.Trim()
                || Regex.IsMatch(filename, "[\\\\/:<>\"|?*\\x00-\\x1f\\x7f]")
                || Regex.IsMatch(filename, "\\A(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³])(?:\\.|\\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                || (extension.Equals(".html", StringComparison.OrdinalIgnoreCase) == false && extension.Equals(".htm", StringComparison.OrdinalIgnoreCase) == false))
                throw new ArgumentException(
                    "Choose a filename ending in .html or .htm inside the authorised output directory.", nameof(filename));

            return Path.Combine(_root, filename);
        }
    }
}
