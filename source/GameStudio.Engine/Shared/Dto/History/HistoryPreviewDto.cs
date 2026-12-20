using System;

namespace GameStudio.Engine
{
    public sealed class HistoryPreviewDto
    {
        public HistoryEntryDto Entry { get; }
        public string SourceText { get; }

        internal HistoryPreviewDto(HistoryEntryDto entry, string sourceText)
        {
            Entry = entry
                ?? throw new ArgumentNullException(nameof(entry));

            SourceText = sourceText
                ?? throw new ArgumentNullException(nameof(sourceText));
        }
    }
}
