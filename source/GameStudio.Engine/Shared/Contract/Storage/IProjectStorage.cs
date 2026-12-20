using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Defines the project file operations available within an admitted storage scope.</summary>
    public interface IProjectStorage
    {
        Task<byte[]?> ReadAsync(string path, CancellationToken cancellation = default);
        Task<ProjectResourceInfoDto?> InspectAsync(string path, CancellationToken cancellation = default);
        Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken cancellation = default);
        Task<IProjectMutation> AcquireMutationAsync(CancellationToken cancellation = default);
    }
}
