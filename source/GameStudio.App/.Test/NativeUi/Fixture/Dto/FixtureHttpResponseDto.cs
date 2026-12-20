using System;
using System.Linq;

namespace GameStudio.App.NativeUiTests
{
    /// <summary>Captures a private copy of the response body and headers for a local HTTP fixture.</summary>
    internal sealed class FixtureHttpResponseDto
    {
        public int Status { get; }
        public string Type { get; }
        public ReadOnlyMemory<byte> Bytes { get; }
        public string Headers { get; }

        public FixtureHttpResponseDto(int status, string type, byte[] bytes, string headers = "")
        {
            Status = status;

            Type = type
                ?? throw new ArgumentNullException(nameof(type));

            Bytes = (bytes
                ?? throw new ArgumentNullException(nameof(bytes))).ToArray();

            Headers = headers
                ?? throw new ArgumentNullException(nameof(headers));
        }
    }
}
