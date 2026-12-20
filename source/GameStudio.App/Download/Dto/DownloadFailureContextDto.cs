using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.App
{
    internal sealed class DownloadFailureContextDto
    {
        public string Address { get; }
        public string Stage { get; }
        public int Hop { get; }
        public long ReceivedBytes { get; }
        public long ElapsedMilliseconds { get; }
        public IReadOnlyList<DownloadHopDto> Responses { get; }

        public DownloadFailureContextDto(Uri address, string stage, int hop, long receivedBytes,
            IEnumerable<DownloadHopDto> responses, long elapsedMilliseconds)
        {
            ArgumentNullException.ThrowIfNull(address);
            ArgumentException.ThrowIfNullOrWhiteSpace(stage);
            ArgumentNullException.ThrowIfNull(responses);
            Address = ErrorDetails.Address(address);
            Stage = stage;
            Hop = hop;
            ReceivedBytes = receivedBytes;
            ElapsedMilliseconds = elapsedMilliseconds;
            Responses = Array.AsReadOnly(responses.ToArray());
        }
    }
}
