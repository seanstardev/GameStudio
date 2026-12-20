using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.App
{
    internal sealed record DiffDownloadResultDto
    {
        public string Text { get; }
        public string Address { get; }
        public int? Status { get; }
        public string? ContentType { get; }
        public long? BodyBytes { get; }
        public IReadOnlyList<DownloadHopDto> Responses { get; }

        public DiffDownloadResultDto(Uri address, string text, int? status = null, string? contentType = null,
            long? bodyBytes = null, IEnumerable<DownloadHopDto>? responses = null)
        {
            ArgumentNullException.ThrowIfNull(address);

            Text = text
                ?? throw new ArgumentNullException(nameof(text));

            Address = ErrorDetails.Address(address);
            Status = status;
            ContentType = contentType;
            BodyBytes = bodyBytes;

            Responses = Array.AsReadOnly(responses?.Take(6).ToArray()
                ?? Array.Empty<DownloadHopDto>());
        }
    }
}
