using System;

namespace GameStudio.Engine
{
    public sealed class SourceDocumentDto
    {
        public string Uid { get; }
        public string Path { get; }
        public string Text { get; }
        public string Section
            => SourceExport.Section(Path, Text);
        public int LineCount { get; }
        public int Utf8Bytes { get; }

        internal SourceDocumentDto(GameResourceDto resource)
        {
            if (resource == null)
                throw new ArgumentNullException(nameof(resource));

            Uid = resource.Uid;
            Path = resource.Path;
            Text = resource.Text;
            LineCount = SourceExport.LineCount(Text);
            Utf8Bytes = System.Text.Encoding.UTF8.GetByteCount(Text);
        }
    }
}
