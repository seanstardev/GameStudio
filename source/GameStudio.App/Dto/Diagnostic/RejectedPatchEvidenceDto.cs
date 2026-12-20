using System;

namespace GameStudio.App
{
    internal sealed record RejectedPatchEvidenceDto
    {
        public string EditSha256 { get; }
        public string ObservedSourceSha256 { get; }
        public string Route { get; }
        public string? ReadId { get; }
        public int AcquisitionCandidate { get; }
        public int BodyInCandidate { get; }
        public string ReceivedText { get; }
        public string ValidatedText { get; }

        public RejectedPatchEvidenceDto(string editSha256, string observedSourceSha256, string route,
            int acquisitionCandidate, int bodyInCandidate, string receivedText, string validatedText, string? readId = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(editSha256);
            ArgumentException.ThrowIfNullOrWhiteSpace(observedSourceSha256);
            ArgumentException.ThrowIfNullOrWhiteSpace(route);
            ArgumentNullException.ThrowIfNull(receivedText);
            ArgumentNullException.ThrowIfNull(validatedText);
            EditSha256 = editSha256;
            ObservedSourceSha256 = observedSourceSha256;
            Route = route;
            ReadId = readId;
            AcquisitionCandidate = acquisitionCandidate;
            BodyInCandidate = bodyInCandidate;
            ReceivedText = receivedText;
            ValidatedText = validatedText;
        }
    }
}
