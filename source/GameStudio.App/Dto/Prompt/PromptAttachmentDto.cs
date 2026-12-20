using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace GameStudio.App
{
    /// <summary>Describes an attachment selected for the current draft.</summary>
    internal sealed record PromptAttachmentDto(string Kind, string Id, string Name, string Scope = "")
    {
        public static PromptAttachmentDto Game { get; } = new("Game", "", "Game");
        public static PromptAttachmentDto Change { get; } = new("Change", "", "Request changes");

        public XElement Write()
            => new XElement("Attachment", new XAttribute("kind", Kind), new XAttribute("id", Id),
                new XAttribute("name", Name), new XAttribute("scope", Scope));

        public static PromptAttachmentDto Read(XElement element)
        {
            ArgumentNullException.ThrowIfNull(element);
            var kind = (string?)element.Attribute("kind");

            var id = (string?)element.Attribute("id")
                ?? "";

            var name = (string?)element.Attribute("name")
                ?? "";

            var scope = (string?)element.Attribute("scope")
                ?? "";

            return kind switch
            {
                "Game" => Game,
                "Resource" when scope is "Game" or "Global" && id.Length > 0 => new("Resource", id, name, scope),
                "Snap" when id.Length == 64 && id.All(c => char.IsAsciiHexDigit(c) && char.IsUpper(c) == false) => new("Snap", id, name),
                _ => throw new InvalidDataException("Unsupported prompt attachment.")
            };
        }
    }
}
