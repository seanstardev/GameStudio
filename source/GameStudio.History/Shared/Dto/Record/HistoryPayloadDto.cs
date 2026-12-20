using System;
using System.IO;
using System.Linq;

namespace GameStudio.History
{
    public sealed class HistoryPayloadDto
    {
        private readonly byte[] _bytes;
        public string Kind { get; }
        public int Bytes
            => _bytes.Length;
        public string Sha256 { get; }

        public HistoryPayloadDto(string kind, byte[] bytes)
        {
            if (kind == null)
                throw new ArgumentNullException(nameof(kind));
            if (kind != "vcdiff" && kind != "literal")
                throw new ArgumentException(
                    "Unsupported binary history codec.", nameof(kind));
            if (bytes == null)
                throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length > HistoryLimits.PayloadBytes)
                throw new InvalidDataException(
                    "History payload exceeds its size limit.");

            Kind = kind;
            _bytes = bytes.ToArray();
            Sha256 = HistoryIdentity.Sha256(_bytes);
        }

        public byte[] CopyBytes()
            => _bytes.ToArray();
    }
}
