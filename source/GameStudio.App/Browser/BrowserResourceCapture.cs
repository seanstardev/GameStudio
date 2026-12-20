using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using GameStudio.Core.Response;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App
{
    // Windows browser adapter only. Draft storage and preview/save are independent of WebView2.
    /// <summary>Handles WebView downloads and context-menu actions that capture resources for a game.</summary>
    internal sealed class BrowserResourceCapture : IDisposable
    {
        private readonly CoreWebView2 _core;
        private readonly ResourceLibraryStore _library;
        private readonly string _project;
        private readonly string _agent;
        private readonly HashSet<ResourceCaptureSession> _captures = new();
        private bool _disposed;
        public bool Enabled { get; set; } = true;
        public event Action<ResourceCaptureSession>? CapturedEvt;

        public BrowserResourceCapture(CoreWebView2 core, ResourceLibraryStore library, string project, string agent)
        {
            _core = core
                ?? throw new ArgumentNullException(nameof(core));

            _library = library
                ?? throw new ArgumentNullException(nameof(library));

            _project = project
                ?? throw new ArgumentNullException(nameof(project));

            _agent = agent
                ?? throw new ArgumentNullException(nameof(agent));

            core.DownloadStarting += DownloadStarting;
            core.ContextMenuRequested += ContextMenuRequested;
        }

        private ResourceCaptureSession Begin()
        {
            var capture = new ResourceCaptureSession(_library, _project, _agent) { CheckForDiff = Enabled };
            _captures.Add(capture);
            CapturedEvt?.Invoke(capture);

            return capture;
        }

        private void DownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs args)
        {
            if (_disposed || Enabled == false || args.Handled || args.Cancel)
                return;
            var filename = ResourceAttachmentLease.Filename(args);
            if (ResourceAttachmentLease.IsReserved(_core, filename))
                return;

            var deferral = args.GetDeferral();
            args.Handled = true;
            var capture = Begin();
            _ = DownloadAsync(capture, args, deferral, filename);
        }

        private async Task DownloadAsync(ResourceCaptureSession capture, CoreWebView2DownloadStartingEventArgs args,
            CoreWebView2Deferral deferral, string filename)
        {
            var operation = args.DownloadOperation;
            BrowserDownloadPath? download = null;
            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var deferred = true;
            void Changed(object? sender, object eventArgs)
            {
                try
                {
                    if (operation.BytesReceived > ResourceLibraryStore.MaximumFileBytes)
                    {
                        operation.Cancel();
                        finished.TrySetException(new IOException(
                            "The resource exceeds 128 MiB."));
                    }
                    else if (operation.State == CoreWebView2DownloadState.Completed)
                        finished.TrySetResult();
                    else if (operation.State == CoreWebView2DownloadState.Interrupted)
                        finished.TrySetException(new IOException(
                            "The resource download was interrupted: " + operation.InterruptReason));
                }
                catch (Exception error) when (error is InvalidOperationException or COMException)
                {
                    finished.TrySetException(error);
                }
            }

            try
            {
                ResourceResponse.ValidateFilename(filename);
                var directory = await capture.CreateStagingAsync();
                capture.Cancellation.ThrowIfCancellationRequested();
                download = new BrowserDownloadPath(Path.Combine(directory, filename));
                args.ResultFilePath = download.FilePath;
                operation.BytesReceivedChanged += Changed;
                operation.StateChanged += Changed;
                deferral.Complete();
                deferred = false;
                Changed(null, EventArgs.Empty);

                await finished.Task.WaitAsync(capture.Cancellation);

                await download.FinishAsync(capture.Cancellation);

                await capture.CompleteAsync(filename, Path.GetFileNameWithoutExtension(filename));
            }
            catch (Exception error)
            {
                try
                {
                    if (deferred)
                        args.Cancel = true;
                    else
                        operation.Cancel();
                }
                catch (Exception closed) when (closed is InvalidOperationException or COMException)
                {
                    // The native controller may already have been released during host teardown.
                }
                capture.Fail(error);
            }
            finally
            {
                try
                {
                    if (deferred)
                        deferral.Complete();
                    operation.BytesReceivedChanged -= Changed;
                    operation.StateChanged -= Changed;
                }
                catch (Exception closed) when (closed is InvalidOperationException or COMException)
                {
                    // A destroyed controller no longer owns native callbacks.
                }
                download?.Dispose();
                _captures.Remove(capture);
            }
        }

        private void ContextMenuRequested(object? sender, CoreWebView2ContextMenuRequestedEventArgs args)
        {
            if (_disposed)
                return;
            var target = args.ContextMenuTarget;

            var text = target.HasSelection
                ? target.SelectionText
                : null;

            var address = target.HasSourceUri
                ? target.SourceUri
                : target.HasLinkUri
                    ? target.LinkUri
                    : null;

            if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(address))
                return;

            var item = _core.Environment.CreateContextMenuItem("Add as Game Studio resource", null, CoreWebView2ContextMenuItemKind.Command);

            item.CustomItemSelected += (_, _) =>
            {
                if (_disposed)
                    return;
                var capture = Begin();
                _ = CaptureTargetAsync(capture, text, address);
            };

            args.MenuItems.Insert(0, _core.Environment.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator));
            args.MenuItems.Insert(0, item);
        }

        private async Task CaptureTargetAsync(ResourceCaptureSession capture, string? text, string? address)
        {
            try
            {
                var directory = await capture.CreateStagingAsync();
                if (string.IsNullOrWhiteSpace(text) == false)
                {
                    if (text.Length > DiffClipboardParser.MaxTextCharacters)
                        throw new IOException(
                            "Selected resource text exceeds the capture limit.");
                    await File.WriteAllTextAsync(Path.Combine(directory, "selection.txt"), text, new UTF8Encoding(false), capture.Cancellation);

                    await capture.CompleteAsync("selection.txt", "Selected text", true);
                }
                else
                {
                    var uri = new Uri(address!, UriKind.Absolute);
                    var filename = Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));
                    if (uri.Scheme is "blob" or "data")
                    {
                        var script = "(async()=>{const r=await fetch(" + JsonSerializer.Serialize(address) + ");if(!r.ok)throw Error('Resource unavailable');const b=await r.blob();if(b.size>8388608)throw Error('Generated resource exceeds 8 MiB');return await new Promise((ok,no)=>{const f=new FileReader();f.onload=()=>ok(f.result);f.onerror=no;f.readAsDataURL(b);});})()";

                        var response = await _core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
                        {
                            expression = script, awaitPromise = true, returnByValue = true
                        })).WaitAsync(capture.Cancellation);

                        using var result = JsonDocument.Parse(response);

                        var encoded = result.RootElement.GetProperty("result").GetProperty("value").GetString()
                            ?? throw new IOException(
                                "The generated resource could not be read.");

                        var separator = encoded.IndexOf(',');
                        if (separator < 0)
                            throw new IOException(
                                "The generated resource did not contain file data.");

                        var mediaType = encoded[5..separator].Split(';')[0];
                        filename = "resource" + Extension(mediaType);

                        await File.WriteAllBytesAsync(Path.Combine(directory, filename), Convert.FromBase64String(encoded[(separator + 1)..]), capture.Cancellation);
                    }
                    else
                    {
                        if (filename.Length == 0)
                            filename = "resource.bin";
                        ResourceResponse.ValidateFilename(filename);
                        using var client = new ResourceDownloadClient(_core.Settings.UserAgent);
                        await client.DownloadAsync(uri, Path.Combine(directory, filename), ResourceLibraryStore.MaximumFileBytes, CookiesAsync, capture.Cancellation);
                        if (ResourceLibraryStore.MediaType(filename) == "application/octet-stream")
                        {
                            var extension = Extension(client.MediaType);

                            if (extension != ".bin")
                            {
                                var named = "resource" + extension;
                                File.Move(Path.Combine(directory, filename), Path.Combine(directory, named));
                                filename = named;
                            }
                        }
                    }

                    await capture.CompleteAsync(filename, Path.GetFileNameWithoutExtension(filename));
                }
            }
            catch (Exception error)
            {
                capture.Fail(error);
            }
            finally
            {
                _captures.Remove(capture);
            }
        }

        private static string Extension(string? mediaType)
            => mediaType?.ToLowerInvariant() switch
            {
                "image/png" => ".png", "image/jpeg" => ".jpg", "image/webp" => ".webp", "image/gif" => ".gif",
                "image/svg+xml" => ".svg", "application/pdf" => ".pdf", "text/plain" => ".txt", _ => ".bin"
            };

        private async Task<string> CookiesAsync(Uri address, CancellationToken cancellation)
        {
            return await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                cancellation.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(_disposed, this);
                var cookies = await _core.CookieManager.GetCookiesAsync(address.AbsoluteUri).WaitAsync(cancellation);

                return string.Join("; ", cookies.Where(cookie => cookie.IsSecure == false || address.Scheme == "https")
                    .Select(cookie => cookie.Name + "=" + cookie.Value));
            });
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            try
            {
                _core.DownloadStarting -= DownloadStarting;
                _core.ContextMenuRequested -= ContextMenuRequested;
            }
            catch (Exception closed) when (closed is InvalidOperationException or COMException)
            {
                // Native host detachment may release the controller before managed disposal.
            }
            foreach (var capture in _captures.ToArray())
                capture.Cancel();
        }
    }
}
