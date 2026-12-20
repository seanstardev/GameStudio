using System;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Retrieves a linked response for a pending request.</summary>
    internal interface IDiffDownloadSource
    {
        Task<string> DownloadDiffLinkAsync(Uri target, CancellationToken cancellation);

        async Task<DiffDownloadResultDto> ReadDiffDownloadAsync(Uri target, CancellationToken cancellation)
            => new(target, await DownloadDiffLinkAsync(target, cancellation));
    }
}
