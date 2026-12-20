using System;

namespace GameStudio.Engine
{
    public sealed class ResponseRouteDto
    {
        public string BindingId { get; }
        public string OutgoingPrompt { get; }

        public ResponseRouteDto(string bindingId, string outgoingPrompt)
        {
            BindingId = bindingId
                ?? throw new ArgumentNullException(nameof(bindingId));

            OutgoingPrompt = outgoingPrompt
                ?? throw new ArgumentNullException(nameof(outgoingPrompt));

            if (string.IsNullOrWhiteSpace(bindingId))
                throw new ArgumentException(
                    "A response binding ID is required.", nameof(bindingId));
        }
    }
}
