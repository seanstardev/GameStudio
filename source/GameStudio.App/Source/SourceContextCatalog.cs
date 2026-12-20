using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GameStudio.App
{
    /// <summary>Reads the embedded resource inventory for the source selection view.</summary>
    internal static class SourceContextCatalog
    {
        public static IReadOnlyList<SourceResourceDto> ReadResources(byte[] html)
        {
            ArgumentNullException.ThrowIfNull(html);

            return Array.AsReadOnly(ReadEntries(html)
                .OrderByDescending(resource => resource.Bytes).ThenBy(resource => resource.Path, StringComparer.Ordinal).ToArray());
        }

        private static IReadOnlyList<SourceResourceDto> ReadEntries(byte[] html)
        {
            var container = GameStudio.Engine.ContainerCodec.Read(new UTF8Encoding(false, true).GetString(html));

            return container.Resources.Where(item => !GameStudio.Engine.GameApi.IsProtectedPath(item.Path))
                .Select(item => new SourceResourceDto(item.Uid, item.Path, Encoding.UTF8.GetByteCount(item.Text),
                    ProjectSourceExport.LineCount(item.Text))).ToArray();
        }

    }
}
