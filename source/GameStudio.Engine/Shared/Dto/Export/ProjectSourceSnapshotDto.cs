using System;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class ProjectSourceSnapshotDto
    {
        private readonly byte[] _html;

        public string SourceHash { get; }
        public GameContainerDto Container { get; }

        internal ProjectSourceSnapshotDto(byte[] html, GameContainerDto container)
        {
            if (html == null)
                throw new ArgumentNullException(nameof(html));

            Container = container
                ?? throw new ArgumentNullException(nameof(container));

            _html = html.ToArray();
            SourceHash = ContentIdentity.Hash(_html);
        }

        public byte[] CopyHtml()
            => _html.ToArray();
    }
}
