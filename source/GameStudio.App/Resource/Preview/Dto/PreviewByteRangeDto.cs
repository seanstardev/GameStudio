using System;
using System.Linq;
using System.Net.Http.Headers;

namespace GameStudio.App
{
    /// <summary>Identifies the requested portion of a preview body.</summary>
    internal sealed class PreviewByteRangeDto
    {
        public int Status { get; }
        public long Start { get; }
        public long Length { get; }

        private PreviewByteRangeDto(int status, long start, long length)
        {
            Status = status;
            Start = start;
            Length = length;
        }

        public static PreviewByteRangeDto Read(string? header, long size)
        {
            if (size < 0)
                throw new ArgumentOutOfRangeException(nameof(size));
            // Unsupported/malformed/multipart ranges are ignored, returning the full body.
            // Browser media requests use one byte range; no multipart buffer is constructed.
            if (RangeHeaderValue.TryParse(header, out var parsed) == false
                || string.Equals(parsed.Unit, "bytes", StringComparison.OrdinalIgnoreCase) == false
                || parsed.Ranges.Count != 1)
                return new PreviewByteRangeDto(200, 0, size);
            var range = parsed.Ranges.Single();

            var start = range.From
                ?? Math.Max(0, size - range.To.GetValueOrDefault());

            var end = range.From.HasValue
                ? Math.Min(range.To
                    ?? size - 1, size - 1)
                : size - 1;

            return start >= size || end < start
                ? new PreviewByteRangeDto(416, 0, 0)
                : new PreviewByteRangeDto(206, start, end - start + 1);
        }
    }
}
