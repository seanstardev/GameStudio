using System;
using System.IO;

namespace GameStudio.App
{
    internal sealed class ResourcePreviewResponseDto
    {
        public Stream Body { get; }
        public int Status { get; }
        public string Reason { get; }
        public string Headers { get; }

        public ResourcePreviewResponseDto(Stream body, int status, string reason, string headers)
        {
            Body = body
                ?? throw new ArgumentNullException(nameof(body));

            Status = status;

            Reason = reason
                ?? throw new ArgumentNullException(nameof(reason));

            Headers = headers
                ?? throw new ArgumentNullException(nameof(headers));
        }
    }
}
