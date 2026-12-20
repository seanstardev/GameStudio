using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Media.Imaging;

namespace GameStudio.App
{
    // Session-owned normalized icon bytes; each view still owns its decoded bitmap.
    /// <summary>Stores provider icons for reuse across agent views.</summary>
    internal static class ProviderFaviconCache
    {
        private static readonly object Gate = new();
        private static readonly Dictionary<string, byte[]> Entries = new(StringComparer.Ordinal);
        private static readonly Queue<string> Order = new();
        private static int _bytes;

        private static byte[]? Cached(Uri provider, Uri? iconSource)
        {
            ArgumentNullException.ThrowIfNull(provider);

            lock (Gate)
            {
                return Entries.TryGetValue(Key(provider, iconSource), out var bytes)
                    ? bytes
                    : null;
            }
        }

        internal static byte[]? Png(Uri provider, Uri? iconSource)
            => Cached(provider, iconSource)?.AsSpan().ToArray();

        public static Bitmap? Create(Uri provider, Uri? iconSource)
        {
            var bytes = Cached(provider, iconSource);
            if (bytes == null)
                return null;

            using var stream = new MemoryStream(bytes, false);

            return new Bitmap(stream);
        }

        public static void Store(Uri provider, Uri? iconSource, Bitmap bitmap)
        {
            ArgumentNullException.ThrowIfNull(provider);
            ArgumentNullException.ThrowIfNull(bitmap);
            if (bitmap.PixelSize.Width > 256 || bitmap.PixelSize.Height > 256)
                return;

            using var stream = new MemoryStream();
            bitmap.Save(stream);
            var bytes = stream.ToArray();
            if (bytes.Length > 256 * 1024)
                return;

            var key = Key(provider, iconSource);
            lock (Gate)
            {
                if (Entries.ContainsKey(key))
                    return;

                while (Entries.Count >= 128 || _bytes + bytes.Length > 4 * 1024 * 1024)
                {
                    var oldest = Order.Dequeue();
                    _bytes -= Entries[oldest].Length;
                    Entries.Remove(oldest);
                }

                Entries.Add(key, bytes);
                Order.Enqueue(key);
                _bytes += bytes.Length;
            }
        }

        private static string Key(Uri provider, Uri? iconSource)
            => provider.GetLeftPart(UriPartial.Authority) + "\n" + iconSource?.AbsoluteUri;
    }
}
