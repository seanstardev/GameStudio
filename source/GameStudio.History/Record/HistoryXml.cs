using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace GameStudio.History
{
    /// <summary>Serialises change records and reads their metadata without requiring full image reconstruction.</summary>
    public static class HistoryXml
    {
        public static string MetadataFingerprint(HistoryMetadataDto metadata)
        {
            if (metadata == null)
                throw new ArgumentNullException(nameof(metadata));

            return HistoryIdentity.Sha256(Encoding.UTF8.GetBytes(MetadataElement(metadata).ToString(SaveOptions.DisableFormatting)));
        }

        public static byte[] Write(HistoryChangeDto change)
        {
            if (change == null)
                throw new ArgumentNullException(nameof(change));

            using var output = new LimitedMemoryStream(HistoryLimits.XmlBytes);
            var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, CloseOutput = false };

            using (var writer = XmlWriter.Create(output, settings))
            {
                writer.WriteStartElement("HistoryChange");
                writer.WriteAttributeString("schemaVersion", "1");
                MetadataElement(change.Metadata).WriteTo(writer);
                WritePayload(writer, "OriginalPatch", "utf8", change.CopyOriginalPatch());
                WritePayload(writer, "LegacyExtras", "utf8", change.CopyLegacyExtras());
                WritePayload(writer, "Undo", change.Undo.Kind, change.Undo.CopyBytes());
                WritePayload(writer, "Redo", change.Redo.Kind, change.Redo.CopyBytes());
                writer.WriteEndElement();
            }

            return output.ToArray();
        }

        public static HistoryMetadataDto ReadMetadata(Stream source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            using var bounded = new CountingReadStream(source);
            using var reader = Reader(bounded);
            Start(reader);

            return ParseMetadata((XElement)XNode.ReadFrom(reader));
        }

        public static HistoryChangeDto Read(Stream source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            using var bounded = new CountingReadStream(source);
            using var reader = Reader(bounded);
            Start(reader);
            var metadata = ParseMetadata((XElement)XNode.ReadFrom(reader));
            bounded.Limit = HistoryLimits.XmlBytes;
            var patch = ReadPayload(reader, "OriginalPatch", HistoryLimits.OriginalPatchBytes);

            if (patch.Kind != "utf8")
                throw new InvalidDataException(
                    "Unsupported original patch encoding.");

            var extras = ReadPayload(reader, "LegacyExtras", HistoryLimits.OriginalPatchBytes);

            if (extras.Kind != "utf8")
                throw new InvalidDataException(
                    "Unsupported legacy metadata encoding.");

            var undo = ReadPayload(reader, "Undo", HistoryLimits.PayloadBytes);
            var redo = ReadPayload(reader, "Redo", HistoryLimits.PayloadBytes);
            reader.MoveToContent();
            reader.ReadEndElement();

            if (reader.MoveToContent() != XmlNodeType.None)
                throw new InvalidDataException(
                    "Unexpected trailing history XML.");

            return new HistoryChangeDto(metadata, patch.Bytes, new HistoryPayloadDto(undo.Kind, undo.Bytes), new HistoryPayloadDto(redo.Kind, redo.Bytes), extras.Bytes);
        }

        internal static XElement MetadataElement(HistoryMetadataDto m)
        {
            var element = new XElement("Metadata",
                new XAttribute("id", m.Id), new XAttribute("gameId", m.GameId),
                new XAttribute("state", m.State), new XAttribute("kind", m.Kind), new XAttribute("sourceFormat", m.SourceFormat),
                new XAttribute("capturedAt", Date(m.CapturedAt)));

            Optional(element, "createdAt", OptionalDate(m.CreatedAt));
            Optional(element, "parentId", m.ParentId);
            Optional(element, "checkpointId", m.CheckpointId);
            Optional(element, "undoneAt", OptionalDate(m.UndoneAt));
            Optional(element, "redoneAt", OptionalDate(m.RedoneAt));
            Optional(element, "documentKey", m.DocumentKey);
            Optional(element, "sourceFormatVersion", m.SourceFormatVersion);
            element.Add(new XElement("Summary", m.Summary));

            if (m.Agent != null)
            {
                var agent = new XElement("Agent", new XAttribute("name", m.Agent.Name));
                Optional(agent, "id", m.Agent.Id);
                Optional(agent, "url", m.Agent.Url);
                Optional(agent, "iconSource", m.Agent.IconSource);
                element.Add(agent);
            }

            element.Add(new XElement("Operations", m.Operations.Select(op =>
            {
                var file = new XElement("File", new XAttribute("operation", op.Operation),
                    new XAttribute("path", op.Path), new XAttribute("description", op.Description));

                Optional(file, "uid", op.Uid);

                return file;
            })));

            element.Add(Image("Before", m.Before), Image("After", m.After));

            if (Encoding.UTF8.GetByteCount(element.ToString()) > HistoryLimits.MetadataBytes)
                throw new InvalidDataException(
                    "History metadata exceeds its permitted limit.");

            return element;
        }

        internal static HistoryMetadataDto ParseMetadata(XElement e)
        {
            Shape(e, "Metadata",
                "id gameId kind sourceFormat createdAt capturedAt parentId checkpointId documentKey sourceFormatVersion state undoneAt redoneAt",
                "Summary Agent Operations Before After");

            if (Encoding.UTF8.GetByteCount(e.ToString()) > HistoryLimits.MetadataBytes)
                throw new InvalidDataException(
                    "History metadata exceeds its permitted limit.");

            var summary = Child(e, "Summary");
            Shape(summary, "Summary", "", "");
            HistoryAgentDto? agent = null;
            var a = e.Element("Agent");

            if (a != null)
            {
                Shape(a, "Agent", "name id url iconSource", "");
                agent = new HistoryAgentDto(Attr(a, "name"), (string?)a.Attribute("id"), (string?)a.Attribute("url"), (string?)a.Attribute("iconSource"));
            }

            var operations = Child(e, "Operations");
            Shape(operations, "Operations", "", "File", true);
            var edits = new List<HistoryOperationDto>();

            foreach (var file in operations.Elements())
            {
                Shape(file, "File", "operation path description uid", "");
                edits.Add(new HistoryOperationDto(Attr(file, "operation"), Attr(file, "path"), Attr(file, "description"), (string?)file.Attribute("uid")));
            }

            var metadata = new HistoryMetadataDto(
                Attr(e, "id"), Attr(e, "gameId"), (string?)e.Attribute("parentId"), summary.Value,
                Attr(e, "kind"), Attr(e, "sourceFormat"), ReadOptionalDate(e, "createdAt"), ParseDate(Attr(e, "capturedAt")),
                ParseImage(Child(e, "Before")), ParseImage(Child(e, "After")), edits, agent,
                (string?)e.Attribute("documentKey"), (string?)e.Attribute("sourceFormatVersion"), Attr(e, "state"),
                ReadOptionalDate(e, "undoneAt"),
                ReadOptionalDate(e, "redoneAt"));

            var checkpointId = (string?)e.Attribute("checkpointId");

            return checkpointId == null
                ? metadata
                : metadata.WithCheckpointId(checkpointId);
        }

        internal static void Shape(XElement e, string name, string attributes, string children, bool repeated = false)
        {
            var allowedAttributes = attributes.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var allowedChildren = children.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            if (e.Name != name || e.Attributes().Any(a => allowedAttributes.Contains(a.Name.ToString()) == false)
                || e.Elements().Any(c => allowedChildren.Contains(c.Name.ToString()) == false)
                || (repeated == false && e.Elements().GroupBy(c => c.Name).Any(g => g.Count() > 1)))
                throw new InvalidDataException(
                    "Unexpected XML structure: " + name);
        }

        internal static string Attr(XElement e, string name)
            => (string?)e.Attribute(name)
                ?? throw new InvalidDataException(
                    "Missing XML attribute: " + name);

        internal static XElement Child(XElement e, string name)
            => e.Element(name)
                ?? throw new InvalidDataException(
                    "Missing XML element: " + name);

        internal static string Date(DateTimeOffset value)
            => value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

        internal static DateTimeOffset ParseDate(string value)
            => DateTimeOffset.ParseExact(value, "o", CultureInfo.InvariantCulture).ToUniversalTime();

        private static string? OptionalDate(DateTimeOffset? value)
            => value.HasValue
                ? Date(value.Value)
                : null;

        private static DateTimeOffset? ReadOptionalDate(XElement element, string name)
            => element.Attribute(name) == null
                ? (DateTimeOffset?)null
                : ParseDate(Attr(element, name));

        private static XmlReader Reader(Stream source)
            => XmlReader.Create(source, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = false,
                MaxCharactersInDocument = HistoryLimits.XmlBytes, IgnoreComments = false, IgnoreWhitespace = true
            });

        private static void Start(XmlReader reader)
        {
            reader.MoveToContent();

            if (reader.Name != "HistoryChange" || reader.NamespaceURI != "" || reader.AttributeCount != 1 || reader.GetAttribute("schemaVersion") != "1")
                throw new InvalidDataException(
                    "Unsupported history XML schema.");

            reader.ReadStartElement("HistoryChange");
            reader.MoveToContent();

            if (reader.Name != "Metadata")
                throw new InvalidDataException(
                    "History metadata must be first.");
        }

        private static void Optional(XElement e, string name, string? value)
        {
            if (value != null)
                e.Add(new XAttribute(name, value));
        }

        private static XElement Image(string name, ImageIdentityDto image)
            => new XElement(name, new XAttribute("bytes", image.Bytes), new XAttribute("sha256", image.Sha256));

        private static ImageIdentityDto ParseImage(XElement e)
        {
            Shape(e, e.Name.ToString(), "bytes sha256", "");

            return new ImageIdentityDto(int.Parse(Attr(e, "bytes"), CultureInfo.InvariantCulture), Attr(e, "sha256"));
        }

        private static void WritePayload(XmlWriter writer, string name, string kind, byte[] bytes)
        {
            writer.WriteStartElement(name);
            writer.WriteAttributeString("encoding", "base64");
            writer.WriteAttributeString("codecVersion", "1");
            writer.WriteAttributeString("kind", kind);
            writer.WriteAttributeString("bytes", bytes.Length.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("sha256", HistoryIdentity.Sha256(bytes));
            writer.WriteBase64(bytes, 0, bytes.Length);
            writer.WriteEndElement();
        }

        private static EncodedPayloadDto ReadPayload(XmlReader reader, string name, int maximum)
        {
            reader.MoveToContent();

            if (reader.Name != name || reader.NamespaceURI != "" || reader.AttributeCount != 5
                || reader.GetAttribute("encoding") != "base64" || reader.GetAttribute("codecVersion") != "1")
                throw new InvalidDataException(
                    "Invalid history payload element: " + name);

            var kind = reader.GetAttribute("kind");
            var hash = reader.GetAttribute("sha256");

            var length = int.Parse(reader.GetAttribute("bytes")
                ?? "-1", CultureInfo.InvariantCulture);

            if (length < 0 || length > maximum || kind == null || hash == null)
                throw new InvalidDataException(
                    "History payload declaration exceeds its limit.");

            using var output = new LimitedMemoryStream(length);
            var buffer = new byte[8192];
            int count;

            while ((count = reader.ReadElementContentAsBase64(buffer, 0, buffer.Length)) > 0)
                output.Write(buffer, 0, count);

            var bytes = output.ToArray();
            HistoryIdentity.Verify(bytes, length, hash);

            return new EncodedPayloadDto(kind, bytes);
        }
    }
}
