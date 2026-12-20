using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Reads a response and releases the corresponding page watch when it is no longer needed.</summary>
    internal interface IDiffResponseSource
    {
        Task<string?> ReadDiffAsync(string diffId, CancellationToken cancellation);
        Task StopDiffWatchAsync(string diffId);
    }
}
