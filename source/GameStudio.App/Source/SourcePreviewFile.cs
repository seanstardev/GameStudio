using System;
using System.IO;
using System.Linq;
using System.Text;

namespace GameStudio.App
{
    internal static class SourcePreviewFile
    {
        public static string Create(byte[] html, string uid, string temporaryRoot)
        {
            ArgumentNullException.ThrowIfNull(html);
            ArgumentException.ThrowIfNullOrWhiteSpace(uid);
            ArgumentException.ThrowIfNullOrWhiteSpace(temporaryRoot);

            var resource = SourceContextCatalog.ReadResources(html).SingleOrDefault(item => item.Uid == uid)
                ?? throw new InvalidOperationException(
                    "This source document is no longer available. Refresh the Source list.");

            var container = GameStudio.Engine.ContainerCodec.Read(new UTF8Encoding(false, true).GetString(html));
            var text = container.Resources.Single(item => item.Uid == uid).Text;
            var basename = resource.Path.Split('/').Last();

            var safe = new string(basename.Select(character => Path.GetInvalidFileNameChars().Contains(character)
                ? '_'
                : character).ToArray());

            var directory = Path.Combine(Path.GetFullPath(temporaryRoot), "Game-Studio-source-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            var target = Path.Combine(directory, safe.Length <= 251
                ? safe + ".txt"
                : "source.txt");

            File.WriteAllText(target, text, new UTF8Encoding(false));

            return target;
        }
    }
}
