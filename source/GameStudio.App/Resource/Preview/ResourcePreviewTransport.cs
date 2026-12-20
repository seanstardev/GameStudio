using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App
{
    // The content owner drains worker IO and response bodies after this browser detaches.
    /// <summary>Serves preview requests from the selected resource content.</summary>
    internal sealed class ResourcePreviewTransport : IDisposable
    {
        private readonly CoreWebView2 _core;
        private readonly ResourcePreviewContent _content;
        private readonly Action<string> _failed;
        private readonly CancellationTokenSource _stop = new();
        private bool _closed;

        public event Action<Exception>? DiagnosticErrorEvt;

        public ResourcePreviewTransport(CoreWebView2 core, ResourcePreviewContent content, Action<string> failed)
        {
            _core = core
                ?? throw new ArgumentNullException(nameof(core));

            _content = content
                ?? throw new ArgumentNullException(nameof(content));

            _failed = failed
                ?? throw new ArgumentNullException(nameof(failed));

            // Deny foreign requests as well as serving admitted files; no preview traffic
            // needs DNS or a network connection, including requests from child frames.
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += OnRequested;
        }

        private async void OnRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
        {
            if (_closed)
                return;
            var deferral = args.GetDeferral();
            ResourcePreviewResponseDto? response = null;

            try
            {
                var headers = args.Request.Headers;

                var range = headers.Contains("Range") && headers.Contains("If-Range") == false
                    ? headers.GetHeader("Range")
                    : null;

                response = await _content.ReadAsync(args.Request.Uri, args.Request.Method, range, _stop.Token);
                if (_closed)
                {
                    response.Body.Dispose();

                    return;
                }
                args.Response = _core.Environment.CreateWebResourceResponse(response.Body, response.Status, response.Reason, response.Headers);
            }
            catch (Exception error)
            {
                response?.Body.Dispose();
                if (_closed == false)
                {
                    DiagnosticErrorEvt?.Invoke(error);

                    args.Response = _core.Environment.CreateWebResourceResponse(
                        new MemoryStream(), 500, "Preview unavailable", "Content-Length: 0\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");

                    _failed("Resource preview: " + error.Message);
                }
            }
            finally
            {
                try { deferral.Dispose(); }
                catch (COMException) when (_closed)
                {
                    // A retired controller cannot receive the deferral completion.
                }
            }
        }

        public void Dispose()
        {
            if (_closed)
                return;
            _closed = true;
            _core.WebResourceRequested -= OnRequested;
            _stop.Cancel();
            _stop.Dispose();
        }
    }
}
