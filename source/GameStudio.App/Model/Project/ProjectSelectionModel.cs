using System;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    // UI-thread admission and identity; callers explicitly own native preparation/commit.
    /// <summary>Serialises project switches and identifies requests superseded while they waited.</summary>
    internal sealed class ProjectSelectionModel
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private long _version;
        private int _pending;
        private TaskCompletionSource? _idle;

        public bool IsSwitching
            => _pending != 0;

        public Task WhenIdle
            => _idle?.Task
                ?? Task.CompletedTask;

        /// <summary>Queues a switch and returns its version. A newer request supersedes earlier versions immediately.</summary>
        public long Request()
        {
            if (_pending++ == 0)
                _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            return ++_version;
        }

        /// <summary>Waits for the preceding switch to release the gate. Check the version again after this await.</summary>
        public Task EnterAsync()
            => _gate.WaitAsync();

        public bool IsCurrent(long version)
            => version == _version;

        /// <summary>Releases one admitted switch and signals idle when no requests remain.</summary>
        public void Complete()
        {
            _gate.Release();
            if (--_pending == 0)
                _idle?.TrySetResult();
        }
    }
}
