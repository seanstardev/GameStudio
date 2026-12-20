using System;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Owns an open project and its workspace admission until close.</summary>
    public sealed class WorkspaceProject : IDisposable
    {
        private readonly ProjectStorageScope _sessionStorage;
        private readonly ProjectStorageScope _externalStorage;
        private readonly IWorkspaceLease _lease;
        private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _closing;

        public string Name { get; }
        public string InitialSourceHash { get; }
        public ProjectSession Session { get; }
        public IProjectStorage Storage
            => _externalStorage;

        public Task Completion
            => _completion.Task;

        internal WorkspaceProject(string name, string initialSourceHash, ProjectSession session,
            ProjectStorageScope sessionStorage, ProjectStorageScope externalStorage, IWorkspaceLease lease)
        {
            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            InitialSourceHash = initialSourceHash
                ?? throw new ArgumentNullException(nameof(initialSourceHash));

            Session = session
                ?? throw new ArgumentNullException(nameof(session));

            _sessionStorage = sessionStorage
                ?? throw new ArgumentNullException(nameof(sessionStorage));

            _externalStorage = externalStorage
                ?? throw new ArgumentNullException(nameof(externalStorage));

            _lease = lease
                ?? throw new ArgumentNullException(nameof(lease));
        }

        public Task CloseAsync()
        {
            if (Interlocked.Exchange(ref _closing, 1) == 0)
            {
                _externalStorage.Dispose();
                var closing = Session.CloseAsync();
                _ = DrainAsync(closing);
            }

            return Completion;
        }

        public void Dispose()
        {
            _ = CloseAsync();
        }

        private async Task DrainAsync(Task closing)
        {
            Exception? failure = null;

            try
            {
                await Task.WhenAll(closing, _externalStorage.Completion).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                failure = error;
            }

            _sessionStorage.Dispose();

            try
            {
                await _sessionStorage.Completion.ConfigureAwait(false);
                _lease.Dispose();

                await _lease.Completion.ConfigureAwait(false);
            }
            catch (Exception error)
            {
                failure = failure == null
                    ? error
                    : new AggregateException(failure, error);
            }

            if (failure == null)
                _completion.TrySetResult(true);
            else
                _completion.TrySetException(failure);
        }
    }
}
