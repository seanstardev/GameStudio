namespace GameStudio.Engine
{
    public sealed class StorageAdmissionDto
    {
        public StorageAdmissionEnum Status { get; }
        public string? ReplyJson { get; }

        internal StorageAdmissionDto(StorageAdmissionEnum status, string? reply = null)
        {
            Status = status;
            ReplyJson = reply;
        }
    }
}
