using System;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class HistoryDetailDto
    {
        private readonly byte[] _before;
        private readonly byte[] _after;

        public HistoryEntryDto Entry { get; }
        public string SourceText { get; }

        internal HistoryDetailDto(HistoryEntryDto entry, string sourceText, byte[] before, byte[] after)
        {
            Entry = entry
                ?? throw new ArgumentNullException(nameof(entry));

            SourceText = sourceText
                ?? throw new ArgumentNullException(nameof(sourceText));

            _before = before.ToArray();
            _after = after.ToArray();
        }

        public byte[] CopyBeforeHtml()
            => _before.ToArray();

        public byte[] CopyAfterHtml()
            => _after.ToArray();
    }
}
