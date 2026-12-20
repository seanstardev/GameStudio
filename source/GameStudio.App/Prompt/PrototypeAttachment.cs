using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Determines the supported starting-point attachment for game creation.</summary>
    internal static class PrototypeAttachment
    {
        public static string Extension(ResourceBundleDto resource)
        {
            ArgumentNullException.ThrowIfNull(resource);

            return resource.Files.Count == 1 && resource.Files[0].MediaType == "text/html"
                ? "html"
                : "zip";
        }

        public static string Write(ResourceBundleDto resource, string directory, ProjectUpload upload)
        {
            ArgumentNullException.ThrowIfNull(resource);
            ArgumentException.ThrowIfNullOrWhiteSpace(directory);
            if (resource.Files.Count == 0 || resource.Files.Count > 16 || resource.Files.Sum(file => file.Bytes) > ResourceLibraryStore.MaximumBundleBytes)
                throw new InvalidDataException(
                    "The starting-point resource exceeds its attachment limits.");

            ArgumentNullException.ThrowIfNull(upload);
            var single = upload.PrototypeExtension == "html";
            var name = upload.PrototypeName;

            using var destination = new FileStream(Path.Combine(directory, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            if (single)
            {
                Copy(resource.Files[0], destination);
            }
            else
            {
                using var archive = new ZipArchive(destination, ZipArchiveMode.Create, true);
                foreach (var file in resource.Files)
                {
                    ResourceResponse.ValidateFilename(file.Name);
                    using var entry = archive.CreateEntry(file.Name, CompressionLevel.Fastest).Open();
                    Copy(file, entry);
                }
            }

            return name;

            void Copy(ResourceFileDto file, Stream output)
            {
                ResourceResponse.ValidateFilename(file.Name);
                if (Path.GetFullPath(file.Path) != Path.GetFullPath(Path.Combine(resource.Directory, file.Name)))
                    throw new UnauthorizedAccessException(
                        "The prototype file leaves its bundle.");
                for (var path = new FileInfo(file.Path).Directory; path != null; path = path.Parent)
                    if ((path.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new UnauthorizedAccessException(
                            "Linked prototype folders cannot be uploaded.");
                if ((File.GetAttributes(file.Path) & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException(
                        "Linked prototype files cannot be uploaded.");
                using var input = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (input.Length != file.Bytes || input.Length > ResourceLibraryStore.MaximumFileBytes)
                    throw new IOException(
                        "A prototype file changed. Reopen its preview before posting.");
                input.CopyTo(output, 65536);
            }
        }
    }
}
