using System;

namespace GameStudio.History
{
    internal sealed class WorkspaceStateDto
    {
        internal string GameId { get; }
        internal string BaseSha256 { get; }
        internal string? TipId { get; }
        internal string? CursorId { get; }
        internal long Revision { get; }

        internal WorkspaceStateDto(string gameId, string baseSha256, string? tipId, string? cursorId, long revision)
        {
            GameId = HistoryIdentity.Identifier(gameId, nameof(gameId));
            BaseSha256 = new ImageIdentityDto(0, baseSha256).Sha256;

            TipId = tipId == null
                ? null
                : HistoryIdentity.Identifier(tipId, nameof(tipId));

            CursorId = cursorId == null
                ? null
                : HistoryIdentity.Identifier(cursorId, nameof(cursorId));

            if (revision < 0)
                throw new ArgumentOutOfRangeException(nameof(revision));

            Revision = revision;
        }
    }
}
