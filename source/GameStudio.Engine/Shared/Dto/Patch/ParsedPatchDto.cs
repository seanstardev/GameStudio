using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class ParsedPatchDto
    {
        public PatchFormatEnum Format { get; }
        public string Summary { get; }
        public string Body { get; }
        public string? EnvironmentId { get; }
        public IReadOnlyList<PatchOperationDto> Operations { get; }

        internal ParsedPatchDto(
            PatchFormatEnum format,
            string summary,
            string body,
            IEnumerable<PatchOperationDto> operations)
            : this(format, summary, body, operations, null)
        {
        }

        internal ParsedPatchDto(PatchFormatEnum format, string summary, string body,
            IEnumerable<PatchOperationDto> operations, string? environmentId)
        {
            Summary = summary
                ?? throw new ArgumentNullException(nameof(summary));

            Body = body
                ?? throw new ArgumentNullException(nameof(body));

            if (operations == null)
                throw new ArgumentNullException(nameof(operations));

            Format = format;
            EnvironmentId = environmentId;
            Operations = Array.AsReadOnly(operations.ToArray());
        }
    }
}
