using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App
{
    // UI thread only. The only navigable document comes from the application assembly.
    /// <summary>Carries requests and replies between the native Engine service and its document processor.</summary>
    internal sealed class EngineBridgeTransport
    {
        private readonly CoreWebView2 _core;
        private readonly string _address = "https://engine-" + Guid.NewGuid().ToString("N") + ".invalid/";
        private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Dictionary<string, TaskCompletionSource<string>> _pending = new(StringComparer.Ordinal);
        private readonly CancellationTokenSource _loss = new();

        private volatile bool _receivedReply;

        public bool ReceivedReply
            => _receivedReply;

        public CancellationToken Lost
            => _loss.Token;

        public Task Ready
            => _ready.Task;

        public EngineBridgeTransport(CoreWebView2 core, byte[] page)
        {
            _core = core
                ?? throw new ArgumentNullException(nameof(core));

            ArgumentNullException.ThrowIfNull(page);
            core.Settings.IsWebMessageEnabled = true;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != _address || Ready.IsCompleted;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);

            core.WebResourceRequested += (_, args) =>
            {
                var allowed = args.Request.Uri == _address && args.Request.Method == "GET";

                var body = allowed
                    ? page
                    : Array.Empty<byte>();

                args.Response = core.Environment.CreateWebResourceResponse(
                    new MemoryStream(body, false),
                    allowed
                        ? 200
                        : 403,
                    allowed
                        ? "OK"
                        : "Forbidden",
                    "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\n" +
                    "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline' blob:; base-uri 'none'");
            };

            core.ProcessFailed += (_, _) => Stop();

            core.NavigationCompleted += (_, args) =>
            {
                if (!args.IsSuccess)
                    Stop();
            };

            core.WebMessageReceived += (_, args) =>
            {
                if (Lost.IsCancellationRequested || args.Source != _address)
                    return;

                var message = args.TryGetWebMessageAsString();
                if (message == "ready/1")
                    _ready.TrySetResult(true);
                else if (message == "failed")
                    Stop();
                else
                {
                    var separator = message.IndexOf('|');
                    if (separator == 32 && _pending.TryGetValue(message.Substring(0, separator), out var pending))
                        pending.TrySetResult(message.Substring(separator + 1));
                }
            };

            core.Navigate(_address);
        }

        public async Task<string> SendAsync(string id, string json, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (Lost.IsCancellationRequested || !Ready.IsCompletedSuccessfully || _core.Source != _address)
                throw new InvalidOperationException(
                    "Game Engine Library is unavailable.");

            var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending.Add(id, response);

            try
            {
                _core.PostWebMessageAsString(json);

                var reply = await response.Task.WaitAsync(cancellation);
                _receivedReply = true;

                return reply;
            }
            finally
            {
                _pending.Remove(id);
            }
        }

        public void Stop()
        {
            _loss.Cancel();
            _ready.TrySetCanceled();
            foreach (var response in _pending.Values)
                response.TrySetCanceled();
        }
    }
}
