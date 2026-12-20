using System;
using System.Threading;

namespace GameStudio.Engine
{
    /// <summary>Keeps project activity admitted until the caller releases its scope.</summary>
    public sealed class ProjectActivityLease : IDisposable
    {
        private ProjectSession? _owner;

        internal ProjectActivityLease(ProjectSession owner)
        {
            _owner = owner
                ?? throw new ArgumentNullException(nameof(owner));
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _owner, null)?.ReleaseActivity();
        }
    }
}
