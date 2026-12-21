using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using static GameStudio.Build.BuildFiles;

namespace GameStudio.Build
{
    /// <summary>Checks the packaged demo envelope without opening an authoring workspace.</summary>
    internal static class DemoReader
    {
        internal static void Validate(byte[] bytes)
        {
            var match = Regex.Match(Utf8.GetString(bytes), "<script type=\"application/json\" id=\"gamestudio-bundle\">([^<]+)</script>");
            if (match.Success == false)
                throw new InvalidDataException("Missing demo catalogue.");

            using var header = JsonDocument.Parse(match.Groups[1].Value);
            var root = header.RootElement;
            var length = root.GetProperty("decodedBytes").GetInt32();
            if (root.GetProperty("encoding").GetString() != "gzip-base64/v1" || root.EnumerateObject().Count() != 3
                || length <= 0 || length > 64 * 1024 * 1024)
                throw new InvalidDataException("Invalid demo archive.");

            var data = root.GetProperty("payload").GetBytesFromBase64();
            if (Convert.ToBase64String(data) != root.GetProperty("payload").GetString())
                throw new InvalidDataException("Invalid demo encoding.");

            using var stream = new MemoryStream(data);
            using var gzip = new GZipStream(stream, CompressionMode.Decompress);
            var decoded = new byte[length];
            gzip.ReadExactly(decoded);
            using var catalog = JsonDocument.Parse(decoded);
            if (gzip.ReadByte() != -1 || catalog.RootElement.GetProperty("format").GetString() != "gamestudio.single-file/v1")
                throw new InvalidDataException("Invalid demo catalogue.");
        }
    }
}
