using System;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Exposes timestamp updates to mutations that support them.</summary>
    public interface IProjectTimestampMutation
    {
        Task SetModifiedAtAsync(string path, DateTimeOffset modifiedAtUtc, string expectedSha256, CancellationToken cancellation = default);
    }
}
