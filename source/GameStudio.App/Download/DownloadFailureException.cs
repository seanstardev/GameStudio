using System;
using System.Collections.Generic;
using System.IO;

namespace GameStudio.App
{
    internal sealed class DownloadFailureException : IOException
    {
        public DownloadFailureContextDto Context { get; }

        public DownloadFailureException(Exception error, Uri address, string stage, int hop, long receivedBytes,
            IEnumerable<DownloadHopDto> responses, long elapsedMilliseconds)
            : base(
                "Download failed during " + stage + ": " + MessageOf(error), error)
        {
            ArgumentNullException.ThrowIfNull(error);
            ArgumentNullException.ThrowIfNull(address);
            ArgumentException.ThrowIfNullOrWhiteSpace(stage);
            ArgumentNullException.ThrowIfNull(responses);

            Context = new DownloadFailureContextDto(address, stage, hop, receivedBytes, responses, elapsedMilliseconds);
        }

        private static string MessageOf(Exception error)
        {
            ArgumentNullException.ThrowIfNull(error);

            return error.Message;
        }
    }
}
