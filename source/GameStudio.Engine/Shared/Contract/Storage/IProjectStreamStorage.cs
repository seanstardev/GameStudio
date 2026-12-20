using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    // Optional streaming read capability. Returned read-only streams are owned by the caller.
    /// <summary>Allows project files to be read without first materialising the entire file.</summary>
    public interface IProjectStreamStorage
    {
        Task<Stream?> OpenReadAsync(string path, CancellationToken cancellation = default);
    }
}
