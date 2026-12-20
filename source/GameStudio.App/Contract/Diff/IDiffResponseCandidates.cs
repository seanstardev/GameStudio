using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Reads multiple possible replies for the same request.</summary>
    internal interface IDiffResponseCandidates
    {
        Task<IReadOnlyList<string>> ReadDiffCandidatesAsync(string diffId, CancellationToken cancellation);
    }
}
