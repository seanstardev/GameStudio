using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;

namespace GameStudio.App.NativeUiTests
{
    /// <summary>Measure input delivery from a worker so a stalled UI cannot silently stop the clock.</summary>
    internal sealed class WorkspaceInputMonitor : IDisposable
    {
        private readonly Window _window;
        private readonly Control _loader;
        private readonly ProgressBar _progress;
        private readonly TextBlock _status;
        private readonly CancellationTokenSource _stop = new();
        private readonly List<(double Delay, string Stage)> _samples = new();
        private Task _worker = Task.CompletedTask;

        internal WorkspaceInputMonitor(Control loader, ProgressBar progress, TextBlock status, Window window)
        {
            _window = window;
            _loader = loader;
            _progress = progress;
            _status = status;
        }

        internal void Start()
            => _worker = Task.Run(() => ProbeAsync(_stop.Token));

        private async Task ProbeAsync(CancellationToken token)
        {
            try
            {
                while (token.IsCancellationRequested == false)
                {
                    var start = Stopwatch.GetTimestamp();

                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        var delay = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        if (_loader.IsVisible == false)
                        {
                            var pending = (HashSet<string>)Program.Field(_window, "_pendingGames");

                            var stage = pending.Count == 0
                                ? "Workspace reveal"
                                : "Background " + ((string[])Program.Field(_window, "_restoreOrder")).First(pending.Contains);

                            _samples.Add((delay, stage));
                            return;
                        }
                        if (_progress.IsEffectivelyVisible == false || _status.IsEffectivelyVisible == false)
                            throw new InvalidOperationException(
                                "A hidden parent masks workspace progress.");

                        _samples.Add((delay, _status.Text
                            ?? ""));
                    }, DispatcherPriority.Input);

                    await Task.Delay(25, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
        }

        internal void Verify(string[] names)
        {
            _stop.Cancel();
            Program.Pump(_worker);
            if (_samples.Count < 2 || names.Any(name => _samples.Any(item => item.Stage.Contains(name)) == false))
                throw new InvalidOperationException(
                    "The dispatcher did not service input while restoring each game.");

            var background = _samples.Where(item => item.Stage.StartsWith("Background ", StringComparison.Ordinal)).Skip(1)
                .Select(item => item.Delay).OrderBy(value => value).ToArray();

            if (background.Length > 0)
                Console.WriteLine($"BACKGROUND after reveal samples={background.Length} p95={background[(background.Length - 1) * 95 / 100]:F1} ms max={background[^1]:F1} ms");

            var sorted = _samples.Select(item => item.Delay).OrderBy(value => value).ToArray();
            Console.WriteLine($"INPUT samples={sorted.Length} median={sorted[sorted.Length / 2]:F1} ms p95={sorted[(sorted.Length - 1) * 95 / 100]:F1} ms max={sorted[^1]:F1} ms");
            foreach (var item in _samples.OrderByDescending(item => item.Delay).Take(4))
                Console.WriteLine($"INPUT slowest {item.Delay:F1} ms on arrival at {item.Stage}");

            // Catch multi-second freezes even when earlier and later samples were fast.
            if (sorted[^1] >= 1000)
                throw new InvalidOperationException(
                    "Startup blocked input for at least a second.");
        }

        public void Dispose()
        {
            _stop.Cancel();
            Program.Pump(_worker);
            _stop.Dispose();
        }
    }
}
