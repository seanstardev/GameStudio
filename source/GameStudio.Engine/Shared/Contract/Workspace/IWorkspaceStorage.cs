using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    // Workspace capabilities remain separate from each project's resource allowlist.
    /// <summary>Provides catalogue reads and controlled access to projects under one workspace root.</summary>
    public interface IWorkspaceStorage
    {
        Task<IReadOnlyList<WorkspaceEntryDto>> ListAsync(CancellationToken cancellation = default);
        Task<byte[]?> ReadGameAsync(string name, CancellationToken cancellation = default);
        IProjectStorage ProjectStorage(string name);
        Task<IWorkspaceMutation> AcquireMutationAsync(CancellationToken cancellation = default);
        Task<IWorkspaceLease> AcquireProjectLeaseAsync(string name, bool exclusive, CancellationToken cancellation = default);
    }
}
