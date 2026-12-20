using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class CandidateReadResultDto
    {
        public string ReadId { get; }
        public string ActivityId { get; }
        public string SourceHash { get; }
        public string? SelectedBody { get; }
        public bool ReportFaults { get; }
        public IReadOnlyList<CandidateFaultDto> Faults { get; }
        public IReadOnlyList<CandidateObservationDto> Observations { get; }

        internal CandidateReadResultDto(
            string readId, string activityId, string sourceHash, string? selectedBody, bool reportFaults,
            IEnumerable<CandidateFaultDto> faults, IEnumerable<CandidateObservationDto> observations)
        {
            ReadId = readId
                ?? throw new ArgumentNullException(nameof(readId));

            ActivityId = activityId
                ?? throw new ArgumentNullException(nameof(activityId));

            SourceHash = sourceHash
                ?? throw new ArgumentNullException(nameof(sourceHash));

            SelectedBody = selectedBody;
            ReportFaults = reportFaults;

            if (faults == null)
                throw new ArgumentNullException(nameof(faults));
            if (observations == null)
                throw new ArgumentNullException(nameof(observations));

            Faults = Array.AsReadOnly(faults.ToArray());
            Observations = Array.AsReadOnly(observations.ToArray());
        }
    }
}
