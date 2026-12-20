using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.App
{
    /// <summary>Captures a prompt library entry for display and reuse.</summary>
    internal sealed record PromptEntryDto
    {
        public string Text { get; }
        public DateTimeOffset? SentAtUtc { get; }
        public DateTimeOffset? SavedAtUtc { get; init; }
        public PromptRequestModeEnum RequestType { get; }

        public IReadOnlyList<PromptAttachmentDto> Attachments { get; }
        public IEnumerable<PromptAttachmentDto> DraftItems
            => RequestType == PromptRequestModeEnum.Project
            ? Attachments.Prepend(PromptAttachmentDto.Change)
            : Attachments;

        public bool Matches(PromptEntryDto other)
            => other.Text == Text && other.RequestType == RequestType && other.Attachments.Count == Attachments.Count
                && Attachments.All(a => other.Attachments.Any(b => (a.Kind, a.Id, a.Scope) == (b.Kind, b.Id, b.Scope)));

        public PromptEntryDto(string text, DateTimeOffset? sentAtUtc)
            : this(text, sentAtUtc, PromptRequestModeEnum.PromptOnly)
        {
        }

        public PromptEntryDto(string text, DateTimeOffset? sentAtUtc, PromptRequestModeEnum requestType,
            IEnumerable<PromptAttachmentDto>? attachments = null)
        {
            ArgumentNullException.ThrowIfNull(text);

            Attachments = Array.AsReadOnly((attachments
                ?? Array.Empty<PromptAttachmentDto>())
                .Where(item => item.Kind != "Change" && (requestType != PromptRequestModeEnum.Project || item.Kind != "Game"))
                .DistinctBy(item => (item.Kind, item.Scope, item.Id)).ToArray());

            if (Attachments.Count == 0)
                ArgumentException.ThrowIfNullOrWhiteSpace(text);
            if (Enum.IsDefined(requestType) == false)
                throw new ArgumentOutOfRangeException(nameof(requestType));
            Text = text.Trim();
            SentAtUtc = sentAtUtc?.ToUniversalTime();
            RequestType = requestType;
        }
    }
}
