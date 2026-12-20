namespace GameStudio.Engine
{
    // Host capability: recycle this exact admitted folder, or fail. Never permanently delete it.
    /// <summary>Delegates recoverable removal to the platform responsible for the workspace.</summary>
    public interface IWorkspaceRecycleBin
    {
        void Recycle(string folder);
    }
}
