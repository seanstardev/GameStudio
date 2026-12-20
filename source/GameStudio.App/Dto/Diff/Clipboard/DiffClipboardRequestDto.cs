using System;

namespace GameStudio.App
{
    internal sealed record DiffClipboardRequestDto
    {
        public string DiffId { get; }
        public string Prompt { get; }
        public string RequestId { get; }

        public DiffClipboardRequestDto(string diffId, string prompt, string? requestId = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(diffId);
            ArgumentNullException.ThrowIfNull(prompt);
            DiffId = diffId;
            Prompt = prompt;

            RequestId = requestId
                ?? diffId;
        }
    }
}
