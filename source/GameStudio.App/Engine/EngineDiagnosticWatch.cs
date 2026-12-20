using System;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    // One operation owns this worker. There is no completion deadline or UI-thread log IO.
    /// <summary>Observes Engine diagnostics for the lifetime of its native owner.</summary>
    internal sealed class EngineDiagnosticWatch : IAsyncDisposable
    {
        private readonly NativeProjectEngine _engine;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _worker;

        public EngineDiagnosticWatch(NativeProjectEngine engine)
        {
            _engine = engine
                ?? throw new ArgumentNullException(nameof(engine));

            _worker = Task.Run(ObserveAsync);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await _stop.CancelAsync().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                DiagnosticFailureReporter.Report("engine-observer-cancel", error);
            }

            try
            {
                await _worker.ConfigureAwait(false);
            }
            catch (Exception error)
            {
                DiagnosticFailureReporter.Report("engine-observer-drain", error);
            }
            finally
            {
                try
                {
                    _stop.Dispose();
                }
                catch (Exception error)
                {
                    DiagnosticFailureReporter.Report("engine-observer-dispose", error);
                }
            }
        }

        private async Task ObserveAsync()
        {
            try
            {
                while (true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), _stop.Token).ConfigureAwait(false);
                    _engine.WriteDiagnostics();
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                // The operation drained. Its final observations are still persisted below.
            }
            catch (Exception error)
            {
                DiagnosticFailureReporter.Report("engine-observer-worker", error);
            }
            finally
            {
                _engine.WriteDiagnostics();
            }
        }
    }
}
