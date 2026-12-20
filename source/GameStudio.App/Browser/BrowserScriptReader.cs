using System;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Serialises page reads so cancelling a wait cannot start a second native scan over the first.</summary>
    internal sealed class BrowserScriptReader
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private Task<string>? _pending;
        public event Action<Exception>? DiagnosticErrorEvt;

        // The operation factory starts only after the preceding native read has completed.
        // Cancellation stops the caller's wait, but must not queue another scan behind a stalled page.
        /// <summary>Starts a page read once the previous native operation has completed. Cancellation only stops the wait.</summary>
        public async Task<string> ReadAsync(Func<Task<string>> execute, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(execute);
            await _gate.WaitAsync(cancellation);

            try
            {
                var previous = _pending;

                if (previous != null)
                {
                    try
                    {
                        await previous.WaitAsync(cancellation);
                    }
                    catch (Exception) when (previous.IsCompleted && cancellation.IsCancellationRequested == false)
                    {
                        // This result belongs to a canceled read. Observe its fault, then start fresh.
                    }
                }

                cancellation.ThrowIfCancellationRequested();
                var operation = execute();
                _pending = operation;

                try
                {
                    return await operation.WaitAsync(cancellation);
                }
                finally
                {
                    if (operation.IsCompleted)
                        _pending = null;
                    else
                        _ = operation.ContinueWith(ObserveCanceledReadFault,
                            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                            TaskScheduler.Default);
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        private void ObserveCanceledReadFault(Task<string> operation)
        {
            // Native ExecuteScript has no cancellation API. Observe a late fault even
            // if this browser is closed before another request drains its retained task.
            if (operation.Exception is { } error)
                DiagnosticErrorEvt?.Invoke(error);
        }
    }
}
