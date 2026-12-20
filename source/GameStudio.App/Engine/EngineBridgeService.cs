using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Hosts document processing and save planning in the shared browser runtime.</summary>
    internal sealed class EngineBridgeService : IRecordPlanner, IGameDocumentBridge
    {
        private readonly TaskCompletionSource<bool> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        // The application retains the shutdown handle even when a diagnostic wrapper times document calls.
        private static EngineBridgeService? _current;
        private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(45);
        private readonly CancellationTokenSource _shutdown = new();
        private volatile EngineBridgeTransport? _transport;
        private BrowserView? _browser;
        private Window? _window;
        private volatile bool _recovering;
        private int _failed;

        public static EngineBridgeService? Current
            => Volatile.Read(ref _current);

        public int Failed
            => Volatile.Read(ref _failed);

        public string? LastFailure { get; private set; }

        private EngineBridgeService()
        {
        }

        public static void Start()
        {
            Dispatcher.UIThread.VerifyAccess();
            if (Current != null)
                return;

            var service = new EngineBridgeService();
            ContainerCodec.Bridge = service;
            Volatile.Write(ref _current, service);
            _ = Task.Run(service.RunAsync);
        }

        public static void Stop()
        {
            Dispatcher.UIThread.VerifyAccess();
            var service = Interlocked.Exchange(ref _current, null);
            if (service == null)
                return;

            ContainerCodec.Bridge = null;
            service._shutdown.Cancel();
            service.Close();
        }

        private void Close()
        {
            _started.TrySetResult(false);
            CloseBrowser();
        }

        private void CloseBrowser()
        {
            _transport?.Stop();
            _browser?.CloseBrowser();
            _window?.Close();
            _transport = null;
            _browser = null;
            _window = null;
        }

        private async Task<EngineBridgeTransport> OpenAsync(byte[] page)
        {
            var token = _shutdown.Token;
            token.ThrowIfCancellationRequested();
            var browser = new BrowserView("engine-bridge");
            _browser = browser;

            _window = new Window
            {
                Content = browser, Width = 64, Height = 64, ShowActivated = false,
                ShowInTaskbar = false, Opacity = 0, SystemDecorations = SystemDecorations.None,
                Position = new PixelPoint(-3000, -3000)
            };

            _window.Show();
            await browser.WhenInitialized.WaitAsync(Deadline, token);
            token.ThrowIfCancellationRequested();
            _transport = browser.OpenEngineTransport(page);
            await _transport.Ready.WaitAsync(Deadline, token);
            token.ThrowIfCancellationRequested();
            _window.Hide();

            return _transport;
        }

        private async Task RunAsync()
        {
            var token = _shutdown.Token;
            var failures = 0;

            try
            {
                using var stream = typeof(EngineBridgeService).Assembly.GetManifestResourceStream("GameStudio.EngineBridge.html")
                    ?? throw new InvalidDataException(
                        "Engine bridge document missing.");

                var page = new byte[stream.Length];
                stream.ReadExactly(page);
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        var transport = await Dispatcher.UIThread.InvokeAsync(() => OpenAsync(page)).ConfigureAwait(false);
                        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, transport.Lost);
                        var active = lifetime.Token;
                        active.ThrowIfCancellationRequested();
                        _recovering = false;
                        _started.TrySetResult(true);
                        await Task.Delay(Timeout.InfiniteTimeSpan, active).ConfigureAwait(false);
                    }
                    catch (Exception error) when (!token.IsCancellationRequested)
                    {
                        // A successful reply resets the renderer restart budget.
                        if (_transport?.ReceivedReply == true)
                            failures = 0;

                        if (failures >= 3)
                            throw;

                        // Keep open stores attached. The interrupted request is never replayed.
                        _recovering = true;
                        _started.TrySetResult(false);
                        Report("restarting " + error.GetType().Name);
                        await Dispatcher.UIThread.InvokeAsync(CloseBrowser);

                        await Task.Delay(TimeSpan.FromSeconds(1 << failures), token).ConfigureAwait(false);
                        failures++;
                    }
                }
            }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested)
                {
                    Report("stopped " + error.GetType().Name);
                    Dispatcher.UIThread.Post(Close);
                }
            }
        }

        private void Report(string reason)
        {
            LastFailure = reason;
            if (Interlocked.Increment(ref _failed) <= 5)
                _ = Program.ErrorLog.RecordAsync("engine-bridge", reason);
        }

        public string ProcessDocument(string kind, string input, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(kind);
            ArgumentNullException.ThrowIfNull(input);

            if (Dispatcher.UIThread.CheckAccess())
                throw new InvalidOperationException(
                    "Game documents must be processed on a worker thread.");

            try
            {
                return RequestAsync(kind, input, cancellation).GetAwaiter().GetResult();
            }
            catch (IOException error)
            {
                throw new IOException(
                    "Game processing is temporarily unavailable. Try again.", error);
            }
        }

        public Task<string> PlanUserAsync(UserSaveRequestDto request, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(request);

            return RequestAsync("user", request.ToInput(), cancellation);
        }

        public Task<string> PlanDataAsync(DataSaveRequestDto request, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(request);

            return RequestAsync("data-plan", request.ToInput(), cancellation);
        }

        private async Task<string> RequestAsync(string kind, object input, CancellationToken cancellation)
        {
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _shutdown.Token);
            lifetime.CancelAfter(kind is "publish" or "read" or "catalog" or "write" or "validate" or "format" or "records" or "source" or "request"
                ? Deadline
                : TimeSpan.FromSeconds(10));
            var token = lifetime.Token;

            try
            {
                await _started.Task.WaitAsync(token).ConfigureAwait(false);
                var transport = _transport;
                if (_recovering || transport == null || transport.Lost.IsCancellationRequested)
                    throw Unavailable();

                var id = Guid.NewGuid().ToString("N");
                var json = JsonSerializer.Serialize(new { id, job = new { kind, input } });
                token.ThrowIfCancellationRequested();

                var result = await Dispatcher.UIThread.InvokeAsync(() => transport.SendAsync(id, json, token))
                    .WaitAsync(token).ConfigureAwait(false);

                if (transport.Lost.IsCancellationRequested || transport != _transport || result == "rejected")
                    throw Unavailable();

                return result;
            }
            catch (Exception error) when (!cancellation.IsCancellationRequested &&
                (error is OperationCanceledException or InvalidOperationException or System.Runtime.InteropServices.COMException))
            {
                throw Unavailable();
            }
        }

        private static IOException Unavailable()
            => new IOException(
                "Saving is temporarily unavailable. No changes were written. Try saving again.");
    }
}
