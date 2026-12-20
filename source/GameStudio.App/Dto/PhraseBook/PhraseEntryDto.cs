using System;

namespace GameStudio.App
{
    internal sealed record PhraseEntryDto
    {
        public string Id { get; }
        public string Text { get; }
        public bool IsChecked { get; }
        public DateTimeOffset? CreatedAtUtc { get; }

        public PhraseEntryDto(string id, string text, bool isChecked, DateTimeOffset? createdAtUtc = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentException.ThrowIfNullOrWhiteSpace(text);
            Id = id;
            Text = text;
            IsChecked = isChecked;
            CreatedAtUtc = createdAtUtc?.ToUniversalTime();
        }
    }
}
