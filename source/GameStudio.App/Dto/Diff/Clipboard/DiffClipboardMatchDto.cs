using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.App
{
    internal sealed class DiffClipboardMatchDto
    {
        public int Generation { get; }
        public string DiffId { get; }
        public IReadOnlyList<string> Candidates { get; }

        public DiffClipboardMatchDto(int generation, string diffId, IEnumerable<string> candidates)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(diffId);
            ArgumentNullException.ThrowIfNull(candidates);
            var owned = candidates.ToArray();
            if (owned.Any(item => item == null))
                throw new ArgumentException(
                    "Clipboard candidates cannot contain null.", nameof(candidates));

            Generation = generation;
            DiffId = diffId;
            Candidates = Array.AsReadOnly(owned);
        }
    }
}
