using System;

namespace GameStudio.Engine
{
    public sealed class CandidateObservationDto
    {
        public string Decision { get; }
        public string Origin { get; }
        public string? Hash { get; }
        public int AcquisitionCandidate { get; }
        public int BodyInCandidate { get; }

        internal CandidateObservationDto(string decision, string origin, string? hash, int candidate, int body)
        {
            Decision = decision
                ?? throw new ArgumentNullException(nameof(decision));

            Origin = origin
                ?? throw new ArgumentNullException(nameof(origin));

            Hash = hash;
            AcquisitionCandidate = candidate;
            BodyInCandidate = body;
        }
    }
}
