using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Provides exclusive workspace operations such as moving or removing a project.</summary>
    public interface IWorkspaceMutation : IWorkspaceLease
    {
        Task CreateStagingAsync(string name, byte[] html, CancellationToken cancellation = default);
        Task RecycleAsync(string name, string expectedSourceHash, int expectedCheckpointCount, CancellationToken cancellation = default);
        Task DeletePermanentlyAsync(string name, string expectedSourceHash, int expectedCheckpointCount, CancellationToken cancellation = default);
        Task MoveAsync(string source, string destination, CancellationToken cancellation = default);
        Task RemoveOwnedStagingAsync(string name, CancellationToken cancellation = default);
    }
}
