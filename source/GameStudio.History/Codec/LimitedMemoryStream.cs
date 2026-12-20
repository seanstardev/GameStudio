using System.IO;

namespace GameStudio.History
{
    /// <summary>Bounds the amount of data a codec can write into memory.</summary>
    internal sealed class LimitedMemoryStream : MemoryStream
    {
        private readonly int _maximum;

        internal LimitedMemoryStream(int maximum, int initialCapacity = 0) : base(initialCapacity)
        {
            _maximum = maximum;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Check(Position + count);
            base.Write(buffer, offset, count);
        }

        public override void WriteByte(byte value)
        {
            Check(Position + 1);
            base.WriteByte(value);
        }

        public override void SetLength(long value)
        {
            Check(value);
            base.SetLength(value);
        }

        private void Check(long value)
        {
            if (value < 0 || value > _maximum)
                throw new InvalidDataException(
                    "Decoded history exceeded its declared size limit.");
        }
    }
}
