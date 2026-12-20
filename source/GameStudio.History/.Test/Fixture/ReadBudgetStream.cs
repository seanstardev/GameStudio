using System.IO;

namespace GameStudio.History.Test
{
    internal sealed class ReadBudgetStream : MemoryStream
    {
        internal int ReadBytes { get; private set; }
        private readonly int _maximum;

        internal ReadBudgetStream(byte[] bytes, int maximum) : base(bytes, false)
        {
            _maximum = maximum;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (ReadBytes + count > _maximum)
                throw new IOException(
                    "Metadata reader attempted to read the payload.");

            var read = base.Read(buffer, offset, count);
            ReadBytes += read;

            return read;
        }
    }
}
