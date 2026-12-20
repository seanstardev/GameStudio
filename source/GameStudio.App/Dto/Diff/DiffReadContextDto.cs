using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace GameStudio.App
{
    /// <summary>Captures the origins, diagnostics and newly observed candidates from a single read.</summary>
    internal sealed class DiffReadContextDto
    {
        public string ReadId { get; } = Guid.NewGuid().ToString("N");
        public DateTimeOffset CapturedAtUtc { get; } = DateTimeOffset.UtcNow;
        public IReadOnlyDictionary<string, string> Origins { get; }
        public DiffReadStatusDto Diagnostics { get; }
        public IReadOnlyList<string> NewCandidates { get; }
        public bool CandidateObservationAvailable { get; }

        public DiffReadContextDto(IReadOnlyDictionary<string, string> origins, DiffReadStatusDto diagnostics)
            : this(origins, diagnostics, null)
        {
        }

        public DiffReadContextDto(IReadOnlyDictionary<string, string> origins, DiffReadStatusDto diagnostics,
            IEnumerable<string>? newCandidates)
        {
            ArgumentNullException.ThrowIfNull(origins);
            ArgumentNullException.ThrowIfNull(diagnostics);
            Origins = new ReadOnlyDictionary<string, string>(origins.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
            Diagnostics = diagnostics;
            CandidateObservationAvailable = newCandidates != null;

            NewCandidates = Array.AsReadOnly(newCandidates?.Distinct(StringComparer.Ordinal).ToArray()
                ?? Array.Empty<string>());
        }
    }
}
