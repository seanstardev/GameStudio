using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App
{
    /// <summary>Observes preview responsiveness and reports stalls to the host.</summary>
    internal sealed class GamePreviewMonitor : IDisposable
    {
        private readonly CoreWebView2 _core;
        private readonly DispatcherTimer _timer;
        private readonly Stopwatch _pending = new();
        private Task? _probe;
        private bool _disposed;
        private bool _unresponsive;

        public bool Active { get; set; }

        public event Action<bool>? ResponsivenessChangedEvt;
        public event Action<Exception>? FailedEvt;

        public GamePreviewMonitor(CoreWebView2 core)
        {
            _core = core
                ?? throw new ArgumentNullException(nameof(core));

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += OnTick;
            _timer.Start();
        }

        private void OnTick(object? sender, EventArgs args)
        {
            if (_disposed || Active == false)
                return;
            if (_probe is { IsCompleted: false })
            {
                if (_pending.Elapsed >= TimeSpan.FromSeconds(8))
                    Present(true);

                return;
            }

            _pending.Restart();
            _probe = ProbeAsync();
        }

        private async Task ProbeAsync()
        {
            try
            {
                // The trusted top-level wrapper only; never inject into a game or provider frame.
                await _core.ExecuteScriptAsync("void 0");
                if (_disposed == false)
                    Present(false);
            }
            catch (Exception error)
            {
                if (_disposed == false)
                {
                    Present(true);
                    FailedEvt?.Invoke(error);
                }
            }
        }

        private void Present(bool unresponsive)
        {
            if (_unresponsive == unresponsive)
                return;

            _unresponsive = unresponsive;
            ResponsivenessChangedEvt?.Invoke(unresponsive);
        }

        public void ReportUnresponsive()
        {
            if (_disposed == false)
                Present(true);
        }

        public void Dispose()
        {
            _disposed = true;
            _timer.Stop();
            _timer.Tick -= OnTick;
        }
    }
}
