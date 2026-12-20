using System;
using System.Threading;

namespace GameStudio.Engine
{
    internal static class DataJsonFormatter
    {
        internal static string FormatSource(string json, string path, CancellationToken cancellation = default)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));
            if (path == null)
                throw new ArgumentNullException(nameof(path));

            return ContainerCodec.Transform("format", json, cancellation, path);
        }

        internal static string Format(string json)
            => FormatSource(json, "Data");
    }
}
