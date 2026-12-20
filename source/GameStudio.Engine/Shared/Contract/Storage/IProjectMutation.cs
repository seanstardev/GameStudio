using System;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    // Own one exclusive project mutation lease. All mutations require an expected image.
    /// <summary>Represents the exclusive write capability for a project operation.</summary>
    public interface IProjectMutation : IDisposable
    {
        Task Completion { get; }
        Task ReplaceAsync(string path, byte[] content, string? expectedSha256, CancellationToken cancellation = default);
        Task DeleteAsync(string path, string expectedSha256, CancellationToken cancellation = default);
    }
}
