using System;

namespace GameStudio.Core.Response
{
    /// <summary>Describes a single file carried in a resource reply.</summary>
    public sealed class ResourcePayloadFileDto
    {
        public string Filename { get; }
        public Uri? Download { get; }
        public string? Content { get; }

        internal ResourcePayloadFileDto(string filename, Uri? download, string? content)
        {
            Filename = filename
                ?? throw new ArgumentNullException(nameof(filename));

            Download = download;
            Content = content;
        }
    }
}
