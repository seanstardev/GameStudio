using System;

namespace GameStudio.App
{
    internal sealed record DiffDownloadLinkDto
    {
        public string Href { get; }
        public string Name { get; }
        public string Text { get; }
        public bool Download { get; }

        public DiffDownloadLinkDto(string href, string name, string text, bool download = false)
        {
            ArgumentNullException.ThrowIfNull(href);
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(text);
            Href = href;
            Name = name;
            Text = text;
            Download = download;
        }
    }
}
