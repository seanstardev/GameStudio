namespace GameStudio.App
{
    /// <summary>Identifies the stage of a patch request, including the wait for an explicit Apply decision.</summary>
    internal enum DiffImportPhaseEnum
    {
        Waiting,
        Processing,
        Ready,
        Blocked,
        Applying,
        Succeeded,
        Failed,
        Canceled,
        Rejected
    }
}
