using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GameStudio.Engine
{
    public sealed class ProjectCreationDto
    {
        public string Origin { get; }
        public string? StartingPointResourceId { get; }
        public bool BaselineCreated { get; }

        public ProjectCreationDto(string origin, string? startingPointResourceId = null, bool baselineCreated = false)
        {
            if (origin == null)
                throw new ArgumentNullException(nameof(origin));
            if (origin != "empty" && origin != "resource" && origin != "import")
                throw new ArgumentException(
                    "Invalid creation origin.", nameof(origin));
            if (origin == "empty"
                ? startingPointResourceId != null
                : startingPointResourceId == null || Regex.IsMatch(startingPointResourceId, "\\Aresource-[a-f0-9]{32}\\z") == false)
                throw new ArgumentException(
                    "A prototype origin requires its complete local resource ID.", nameof(startingPointResourceId));

            Origin = origin;
            StartingPointResourceId = startingPointResourceId;
            BaselineCreated = baselineCreated;
        }

        public bool IsCreating(System.Collections.Generic.IEnumerable<HistoryEntryDto> history)
        {
            if (history == null)
                throw new ArgumentNullException(nameof(history));

            return BaselineCreated == false && history.Any(item => item.State == HistoryStateEnum.Applied && item.Kind == "regular") == false;
        }

        internal XElement ToXml()
            => new XElement("Creation", new XAttribute("origin", Origin),
                StartingPointResourceId == null
                    ? null
                    : new XAttribute("startingPointResourceId", StartingPointResourceId),
                BaselineCreated
                    ? new XAttribute("baselineCreated", true)
                    : null);

        internal static ProjectCreationDto? Read(XElement? element)
        {
            if (element == null)
                return null;
            if (element.Name != "Creation" || element.HasElements
                || element.Attributes().Any(attribute => attribute.Name != "origin" && attribute.Name != "startingPointResourceId" && attribute.Name != "baselineCreated"))
                throw new InvalidDataException(
                    "Invalid game creation metadata.");
            var baseline = (string?)element.Attribute("baselineCreated");
            if (baseline != null && baseline != "true" && baseline != "false")
                throw new InvalidDataException(
                    "Invalid creation baseline state.");

            return new ProjectCreationDto((string?)element.Attribute("origin")
                ?? "", (string?)element.Attribute("startingPointResourceId"), baseline == "true");
        }

        internal byte[] InitialState()
            => new UTF8Encoding(false).GetBytes(new XElement("StudioState", new XAttribute("version", 1),
                new XElement("Preferences"), new XElement("Listeners"), ToXml()).ToString());
    }
}
