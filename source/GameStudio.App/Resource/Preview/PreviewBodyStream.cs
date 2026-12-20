using System;
using System.IO;

namespace GameStudio.App
{
    // EOF releases the file; the preview owner also releases abandoned responses.
    /// <summary>Exposes the response body for a resource preview.</summary>
    internal sealed class PreviewBodyStream : Stream
    {
        private readonly object _gate = new();
        private readonly Action<PreviewBodyStream> _released;
        private FileStream? _file;
        private readonly long _length;
        private long _position;

        public PreviewBodyStream(FileStream file, long start, long length, Action<PreviewBodyStream> released)
        {
            _file = file
                ?? throw new ArgumentNullException(nameof(file));

            _released = released
                ?? throw new ArgumentNullException(nameof(released));

            if (start < 0 || length < 0 || start > file.Length || length > file.Length - start)
                throw new ArgumentOutOfRangeException(nameof(length));
            file.Position = start;
            _length = length;
        }

        public override bool CanRead
            => true;

        public override bool CanSeek
            => false;

        public override bool CanWrite
            => false;

        public override long Length
            => _length;

        public override long Position
        {
            get { lock (_gate) return _position; }
            set
                => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            if (offset < 0 || count < 0 || offset > buffer.Length - count)
                throw new ArgumentOutOfRangeException(nameof(count));

            lock (_gate)
            {
                if (_position == _length)
                    return 0;
                ObjectDisposedException.ThrowIf(_file == null, this);

                try
                {
                    var read = _file.Read(buffer, offset, (int)Math.Min(count, _length - _position));
                    if (read == 0 && count != 0)
                        throw new EndOfStreamException(
                            "The resource changed before its response finished.");
                    _position += read;
                    if (_position == _length)
                        Dispose();

                    return read;
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                FileStream? file;

                lock (_gate)
                {
                    file = _file;
                    _file = null;
                }
                if (file != null)
                {
                    file.Dispose();
                    _released(this);
                }
            }
            base.Dispose(disposing);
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
