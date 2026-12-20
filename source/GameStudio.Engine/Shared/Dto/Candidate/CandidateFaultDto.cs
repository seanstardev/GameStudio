using System;

namespace GameStudio.Engine
{
    public sealed class CandidateFaultDto
    {
        public string Hash { get; }
        public string Origin { get; }
        public string Reason { get; }
        public PatchDiagnosticDto Diagnostic { get; }
        public bool Repeated { get; }
        public int AcquisitionCandidate { get; }
        public int BodyInCandidate { get; }

        internal CandidateFaultDto(string hash, string origin, string reason, PatchDiagnosticDto diagnostic, bool repeated, int candidate, int body)
        {
            Hash = hash
                ?? throw new ArgumentNullException(nameof(hash));

            Origin = origin
                ?? throw new ArgumentNullException(nameof(origin));

            Reason = reason
                ?? throw new ArgumentNullException(nameof(reason));

            Diagnostic = diagnostic
                ?? throw new ArgumentNullException(nameof(diagnostic));

            Repeated = repeated;
            AcquisitionCandidate = candidate;
            BodyInCandidate = body;
        }
    }
}
