namespace GameStudio.Engine
{
    public sealed class RecordWriteResultDto
    {
        public GameRecordDto? Record { get; }
        public bool Deleted { get; }

        internal RecordWriteResultDto(GameRecordDto? record, bool deleted)
        {
            Record = record;
            Deleted = deleted;
        }
    }
}
