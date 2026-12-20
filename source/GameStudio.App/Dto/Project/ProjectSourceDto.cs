using System;

namespace GameStudio.App
{
    /// <summary>Carries a snapshot of the selected project's source for use outside the live session.</summary>
    internal sealed class ProjectSourceDto
    {
        private readonly byte[] _html;

        public ProjectSourceDto(byte[] html)
        {
            ArgumentNullException.ThrowIfNull(html);
            _html = (byte[])html.Clone();
        }

        public byte[] CopyHtml()
            => (byte[])_html.Clone();
    }
}
