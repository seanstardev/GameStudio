using System;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace GameStudio.History
{
    /// <summary>Encodes session state and checks it against the expected history identity.</summary>
    internal static class SessionXml
    {
        internal static byte[] State(WorkspaceStateDto state)
        {
            var element = new XElement("HistoryState", new XAttribute("schemaVersion", "1"),
                new XAttribute("gameId", state.GameId), new XAttribute("baseSha256", state.BaseSha256),
                new XAttribute("revision", state.Revision));

            if (state.TipId != null)
                element.Add(new XAttribute("tipId", state.TipId));
            if (state.CursorId != null)
                element.Add(new XAttribute("cursorId", state.CursorId));

            return Bytes(element);
        }

        internal static WorkspaceStateDto State(byte[] bytes)
        {
            var e = Read(bytes);
            HistoryXml.Shape(e, "HistoryState", "schemaVersion gameId baseSha256 revision tipId cursorId", "");
            Version(e);

            return new WorkspaceStateDto(
                HistoryXml.Attr(e, "gameId"), HistoryXml.Attr(e, "baseSha256"),
                (string?)e.Attribute("tipId"), (string?)e.Attribute("cursorId"), XmlConvert.ToInt64(HistoryXml.Attr(e, "revision")));
        }

        // Fingerprints use the original compact form, independently of disk presentation.
        internal static byte[] Bytes(XElement element)
            => Serialize(element, SaveOptions.DisableFormatting);

        internal static byte[] FormattedBytes(XElement element)
            => Serialize(element, SaveOptions.None);

        private static byte[] Serialize(XElement element, SaveOptions options)
        {
            var bytes = Encoding.UTF8.GetBytes(element.ToString(options));

            if (bytes.Length > HistoryLimits.MetadataBytes)
                throw new InvalidDataException(
                    "Session XML exceeds its limit.");

            return bytes;
        }

        internal static XElement Read(byte[] bytes)
        {
            if (bytes.Length > HistoryLimits.MetadataBytes)
                throw new InvalidDataException(
                    "Session XML exceeds its limit.");

            using var input = new MemoryStream(bytes, false);

            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true,
                MaxCharactersInDocument = HistoryLimits.MetadataBytes
            });

            return XDocument.Load(reader).Root
                ?? throw new InvalidDataException(
                    "Missing XML root.");
        }

        internal static void Version(XElement element)
        {
            if (HistoryXml.Attr(element, "schemaVersion") != "1")
                throw new InvalidDataException(
                    "Unsupported session XML schema.");
        }

        internal static byte[] Required(IHistoryLease lease, string path, int maximum = HistoryLimits.XmlBytes)
        {
            using var input = lease.OpenRead(path)
                ?? throw new FileNotFoundException(
                    "Required history resource is missing.", path);

            if (!input.CanSeek)
            {
                using var output = new LimitedMemoryStream(maximum);
                input.CopyTo(output);

                return output.ToArray();
            }

            var length = input.Length - input.Position;
            if (length < 0 || length > maximum)
                throw new InvalidDataException(
                    "History resource exceeds its size limit.");

            var bytes = new byte[(int)length];
            var offset = 0;
            while (offset < bytes.Length)
            {
                var count = input.Read(bytes, offset, bytes.Length - offset);
                if (count == 0)
                    throw new EndOfStreamException(
                        "History resource ended before its declared length.");

                offset += count;
            }

            if (input.ReadByte() != -1)
                throw new InvalidDataException(
                    "History resource exceeds its declared length.");

            return bytes;
        }

        // One scratch buffer per verification pass, even when the lease wraps a file stream.
        internal static bool Matches(IHistoryLease lease, string path, byte[] expected, byte[] buffer)
        {
            using var input = lease.OpenRead(path)
                ?? throw new FileNotFoundException(
                    "Required history resource is missing.", path);

            var offset = 0;
            while (true)
            {
                var count = input.Read(buffer, 0, buffer.Length);
                if (count == 0)
                    return offset == expected.Length;

                if (count > expected.Length - offset || !buffer.AsSpan(0, count).SequenceEqual(expected.AsSpan(offset, count)))
                    return false;

                offset += count;
            }
        }
    }
}
