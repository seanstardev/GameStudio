namespace GameStudio.History
{
    public sealed class HistoryPositionDto
    {
        public string GameId { get; }
        public string? TipId { get; }
        public string? CursorId { get; }
        public string CurrentSha256 { get; }
        public long Revision { get; }

        internal HistoryPositionDto(HistorySnapshotDto snapshot)
        {
            GameId = snapshot.State.GameId;
            TipId = snapshot.State.TipId;
            CursorId = snapshot.State.CursorId;
            CurrentSha256 = snapshot.CurrentSha256;
            Revision = snapshot.State.Revision;
        }
    }
}
