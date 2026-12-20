using System;

namespace GameStudio.Engine
{
    public sealed class ResponseCandidateDto
    {
        public string Text { get; }
        public string Origin { get; }
        public bool BoundBody { get; }
        public bool NewObservation { get; }

        public ResponseCandidateDto(string text, string origin, bool boundBody = false, bool newObservation = false)
        {
            Text = text
                ?? throw new ArgumentNullException(nameof(text));

            Origin = origin
                ?? throw new ArgumentNullException(nameof(origin));

            if (string.IsNullOrWhiteSpace(origin))
                throw new ArgumentException(
                    "An acquisition origin is required.", nameof(origin));

            BoundBody = boundBody;
            NewObservation = newObservation;
        }
    }
}
