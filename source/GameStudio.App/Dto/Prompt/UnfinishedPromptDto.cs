using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace GameStudio.App
{
    /// <summary>Keeps exact editor text and ordered attachment references, independently of prompt history.</summary>
    internal sealed class UnfinishedPromptDto
    {
        public string Text { get; }
        public IReadOnlyList<PromptAttachmentDto> Attachments { get; }

        public UnfinishedPromptDto(string text, IEnumerable<PromptAttachmentDto> attachments)
        {
            ArgumentNullException.ThrowIfNull(attachments);

            Text = text
                ?? throw new ArgumentNullException(nameof(text));

            Attachments = Array.AsReadOnly(attachments.ToArray());
        }

        public XElement Write()
            => new XElement("Draft", new XAttribute("text", Text), Attachments.Select(item => item.Write()));

        public static UnfinishedPromptDto Read(XElement element)
        {
            ArgumentNullException.ThrowIfNull(element);
            if (element.Elements().Any(child => child.Name != "Attachment"))
                throw new InvalidDataException("Unsupported prompt draft attachment.");

            var text = (string?)element.Attribute("text")
                ?? throw new InvalidDataException("Missing prompt draft text.");

            var attachments = element.Elements("Attachment").Select(item => (string?)item.Attribute("kind") == "Change"
                ? PromptAttachmentDto.Change
                : PromptAttachmentDto.Read(item));

            return new UnfinishedPromptDto(text, attachments);
        }
    }
}
