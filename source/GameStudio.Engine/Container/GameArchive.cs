using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace GameStudio.Engine
{
    /// <summary>Stores the exact editable script body inside a playable gzip envelope.</summary>
    public static class GameArchive
    {
        private const string Script = "<script type=\"application/json\" id=\"gamestudio-bundle\">";
        private const string Marker = "<!-- gamestudio:archive/v1 -->\n";
        private const string EncodingName = "gzip-base64/v1";
        private static readonly UTF8Encoding Utf8 = new(false, true);

        public static byte[] Pack(byte[] html)
        {
            var text = ReadHtml(html);
            var script = text.IndexOf(Script, StringComparison.Ordinal);
            if (script < 0)
                return html;

            var start = script + Script.Length;
            var end = FindEnd(text, start);
            var body = text.Substring(start, end - start);
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("encoding", out _))
                return html;

            var raw = Utf8.GetBytes(body);
            using var buffer = new MemoryStream();
            using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal, true))
                gzip.Write(raw, 0, raw.Length);

            var envelope = "{\"encoding\":\"" + EncodingName + "\",\"decodedBytes\":"
                + raw.Length.ToString(CultureInfo.InvariantCulture) + ",\"payload\":\"" + Convert.ToBase64String(buffer.ToArray()) + "\"}";

            return CheckedBytes(text.Substring(0, script) + Marker + Script + envelope + text.Substring(end));
        }

        public static byte[] Expand(byte[] html)
        {
            var text = ReadHtml(html);
            var marker = text.IndexOf(Marker + Script, StringComparison.Ordinal);
            if (marker < 0)
                return html;

            var start = marker + Marker.Length + Script.Length;
            var end = FindEnd(text, start);
            using var document = JsonDocument.Parse(text.Substring(start, end - start));
            var envelope = document.RootElement;
            var length = envelope.GetProperty("decodedBytes").GetInt32();
            var head = text.Substring(0, marker) + Script;
            var tail = text.Substring(end);
            if (envelope.GetProperty("encoding").GetString() != EncodingName || length <= 0
                || length > ContainerCodec.MaximumBytes - Utf8.GetByteCount(head) - Utf8.GetByteCount(tail))
                throw new InvalidDataException("Invalid archived game size or encoding.");

            using var input = new MemoryStream(envelope.GetProperty("payload").GetBytesFromBase64(), false);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            var raw = new byte[length];
            var offset = 0;
            while (offset < length)
            {
                var count = gzip.Read(raw, offset, length - offset);
                if (count == 0)
                    throw new InvalidDataException("Incomplete game archive.");

                offset += count;
            }

            if (gzip.ReadByte() != -1)
                throw new InvalidDataException("Game archive exceeds its declared length.");

            return CheckedBytes(head + Utf8.GetString(raw) + tail);
        }

        private static int FindEnd(string text, int start)
        {
            var end = text.IndexOf("</script>", start, StringComparison.Ordinal);
            if (end <= start)
                throw new InvalidDataException("Missing game bundle terminator.");

            return end;
        }

        private static string ReadHtml(byte[] html)
        {
            if (html == null)
                throw new ArgumentNullException(nameof(html));
            if (html.Length > ContainerCodec.MaximumBytes)
                throw new InvalidDataException("Game exceeds 64 MiB.");

            return Utf8.GetString(html);
        }

        private static byte[] CheckedBytes(string text)
        {
            if (Utf8.GetByteCount(text) > ContainerCodec.MaximumBytes)
                throw new InvalidDataException("Game exceeds 64 MiB.");

            return Utf8.GetBytes(text);
        }
    }
}
