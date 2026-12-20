using System;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Serialises browser commands and tracks an outstanding command beyond the caller's deadline.</summary>
    internal sealed class BrowserPostingTransport
    {
        private readonly TimeSpan _deadline;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private Task<string>? _pending;

        public bool HasPendingCommand
            => _pending is { IsCompleted: false };

        public BrowserPostingTransport(TimeSpan deadline)
        {
            if (deadline <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(deadline));
            _deadline = deadline;
        }

        public async Task<string> SendAsync(Func<Task<string>> send)
        {
            ArgumentNullException.ThrowIfNull(send);
            if (await _gate.WaitAsync(0) == false)
                throw new InvalidOperationException(
                    "This AI page is already receiving a post.");

            try
            {
                if (_pending is { IsCompleted: false })
                    throw new InvalidOperationException(
                        "The earlier post is still pending in this AI page. Use another agent or refresh this page; do not post it twice.");
                var operation = send();
                _pending = operation;

                try
                {
                    return await operation.WaitAsync(_deadline);
                }
                catch (TimeoutException error)
                {
                    // The deadline ends our wait. Chromium may still post, so keep tracking this command until it settles.
                    _ = operation.ContinueWith(failed => _ = failed.Exception, CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

                    throw new TimeoutException(
                        "Chromium has not acknowledged the posting command yet. It may still complete; check the chat before retrying. Your draft has been kept.", error);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}
