using System;

namespace GameStudio.App
{
    /// <summary>Reports whether a candidate was accepted for review and carries the preview or rejection details.</summary>
    internal sealed record DiffValidationDto
    {
        public bool Valid { get; }
        public UpdatePreviewDto? Preview { get; init; }
        public string? Reason { get; }
        public string? Details { get; }

        public DiffValidationDto(bool valid, string? reason = null, string? details = null)
        {
            if (valid == false)
                ArgumentException.ThrowIfNullOrWhiteSpace(reason);

            Valid = valid;
            Reason = reason;
            Details = details;
        }
    }
}
