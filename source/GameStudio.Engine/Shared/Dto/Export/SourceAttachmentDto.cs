using System;
using System.Text;

namespace GameStudio.Engine
{
    public sealed class SourceAttachmentDto
    {
        public string Filename { get; }
        public string Text { get; }
        public bool ReadOnly { get; }
        public Guid? UploadSet { get; }

        internal SourceAttachmentDto(string filename, string text, bool readOnly, Guid? uploadSet = null)
        {
            Filename = filename
                ?? throw new ArgumentNullException(nameof(filename));

            Text = text
                ?? throw new ArgumentNullException(nameof(text));

            ReadOnly = readOnly;
            UploadSet = uploadSet;
        }

        public byte[] CopyBytes()
            => new UTF8Encoding(false, true).GetBytes(Text);
    }
}
