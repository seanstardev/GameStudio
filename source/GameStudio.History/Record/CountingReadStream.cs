using System;
using System.IO;

namespace GameStudio.History
{
    /// <summary>Tracks bytes read while consuming a history stream.</summary>
    internal sealed class CountingReadStream : Stream
    {
        private readonly Stream _source;
        private long _read;
        internal long Limit { get; set; } = HistoryLimits.MetadataBytes + 16384;

        internal CountingReadStream(Stream source)
        {
            _source = source
                ?? throw new ArgumentNullException(nameof(source));
        }

        public override bool CanRead
            => _source.CanRead;
        public override bool CanSeek
            => false;
        public override bool CanWrite
            => false;
        public override long Length
            => throw new NotSupportedException();
        public override long Position
        {
            get
                => _read;
            set
                => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            // A small bounded lookahead permits XmlReader buffering across Metadata's end.
            var available = Limit - _read;

            if (available <= 0)
                throw new InvalidDataException(
                    "History XML exceeded the permitted read limit.");

            var read = _source.Read(buffer, offset, (int)Math.Min(count, available));
            _read += read;

            return read;
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(long value)
            => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();
    }
}
