using System;
using System.Linq;

namespace GameStudio.History
{
    public sealed class HistoryImagesDto
    {
        private readonly byte[] _before;
        private readonly byte[] _after;

        internal HistoryImagesDto(byte[] before, byte[] after)
        {
            if (before == null)
                throw new ArgumentNullException(nameof(before));
            if (after == null)
                throw new ArgumentNullException(nameof(after));

            _before = before.ToArray();
            _after = after.ToArray();
        }

        public byte[] CopyBeforeHtml()
            => _before.ToArray();

        public byte[] CopyAfterHtml()
            => _after.ToArray();
    }
}
