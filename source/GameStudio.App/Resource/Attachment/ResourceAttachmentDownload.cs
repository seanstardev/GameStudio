using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using GameStudio.Core.Response;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App
{
    /// <summary>Reads a browser attachment into a new staging file under a byte limit and a deadline.</summary>
    internal static class ResourceAttachmentDownload
    {
        public static async Task ReadAsync(CoreWebView2 core, Uri address, string id, string destination,
            long maximum, Action ensureCurrent, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(core);
            ArgumentNullException.ThrowIfNull(ensureCurrent);
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentException.ThrowIfNullOrWhiteSpace(destination);
            if (maximum <= 0 || Path.IsPathFullyQualified(destination) == false || File.Exists(destination))
                throw new IOException(
                    "The attachment needs a new staging file and a positive download limit.");
            var filename = ResourceResponse.AttachmentFilename(address);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromMinutes(2));
            var token = deadline.Token;
            ensureCurrent();
            var frameText = await core.CallDevToolsProtocolMethodAsync("Page.getFrameTree", "{}").WaitAsync(token);
            using var frameDocument = JsonDocument.Parse(frameText);
            var frameId = frameDocument.RootElement.GetProperty("frameTree").GetProperty("frame").GetProperty("id").GetString();

            var worldText = await core.CallDevToolsProtocolMethodAsync("Page.createIsolatedWorld", JsonSerializer.Serialize(new
            {
                frameId, worldName = "GameStudioResourceAttachment"
            })).WaitAsync(token);

            using var worldDocument = JsonDocument.Parse(worldText);
            var contextId = worldDocument.RootElement.GetProperty("executionContextId").GetInt32();
            using var download = new BrowserDownloadPath(destination);
            var lease = new ResourceAttachmentLease(core, filename);
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var terminal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            CoreWebView2DownloadOperation? operation = null;
            var armed = false;

            void CancelOperation()
            {
                try
                {
                    if (operation?.State == CoreWebView2DownloadState.InProgress)
                        operation.Cancel();
                }
                catch { /* A destroyed controller already ended its download. */ }
            }

            void Fail(Exception error)
            {
                if (completion.TrySetException(error))
                    CancelOperation();
            }

            void Monitor(object? sender, object args)
            {
                try
                {
                    if (operation == null)
                        return;
                    if (operation.State != CoreWebView2DownloadState.InProgress)
                        terminal.TrySetResult();
                    ensureCurrent();
                    if (operation.BytesReceived > maximum || operation.TotalBytesToReceive > (ulong)maximum)
                    {
                        Fail(new IOException(
                            "The chat attachment exceeds the resource download limit."));
                    }
                    else if (operation.State == CoreWebView2DownloadState.Completed)
                    {
                        completion.TrySetResult();
                    }
                    else if (operation.State == CoreWebView2DownloadState.Interrupted)
                    {
                        Fail(new IOException(
                            "The chat attachment download was interrupted: " + operation.InterruptReason + ". Retry this delivery."));
                    }
                }
                catch (Exception error)
                {
                    Fail(error);
                }
            }

            void Starting(object? sender, CoreWebView2DownloadStartingEventArgs args)
            {
                if (armed == false || operation != null || completion.Task.IsCompleted)
                    return;
                var proposed = ResourceAttachmentLease.Filename(args);
                if (string.Equals(proposed, filename, StringComparison.OrdinalIgnoreCase) == false)
                    return;

                try
                {
                    ensureCurrent();
                    if (Uri.TryCreate(args.DownloadOperation.Uri, UriKind.Absolute, out var target) == false
                        || target.Scheme is not ("http" or "https" or "blob" or "data") || target.UserInfo.Length != 0)
                        throw new IOException(
                            "The chat attachment did not start a supported browser download.");
                    if (File.Exists(destination))
                        throw new IOException(
                            "The attachment staging file already exists. Retry this delivery.");
                    args.Handled = true;
                    args.ResultFilePath = download.FilePath;
                    operation = args.DownloadOperation;
                    operation.BytesReceivedChanged += Monitor;
                    operation.StateChanged += Monitor;
                    Monitor(null, EventArgs.Empty);
                }
                catch (Exception error)
                {
                    args.Cancel = true;
                    Fail(error);
                }
            }

            void SourceChanged(object? sender, CoreWebView2SourceChangedEventArgs args)
            {
                try { ensureCurrent(); }
                catch (Exception error) { Fail(error); }
            }

            void ContentLoading(object? sender, CoreWebView2ContentLoadingEventArgs args)
            {
                try { ensureCurrent(); }
                catch (Exception error) { Fail(error); }
            }

            void PermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs args)
            {
                if (armed == false || operation != null || completion.Task.IsCompleted
                    || args.PermissionKind != CoreWebView2PermissionKind.MultipleAutomaticDownloads)
                    return;

                try
                {
                    ensureCurrent();
                    if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var requesting) == false
                        || Uri.TryCreate(core.Source, UriKind.Absolute, out var conversation) == false
                        || requesting.GetLeftPart(UriPartial.Authority) != conversation.GetLeftPart(UriPartial.Authority))
                        return;

                    args.SavesInProfile = false;
                    args.State = CoreWebView2PermissionState.Allow;
                    args.Handled = true;
                }
                catch (Exception error)
                {
                    args.State = CoreWebView2PermissionState.Deny;
                    args.Handled = true;
                    Fail(error);
                }
            }

            core.PermissionRequested += PermissionRequested;
            core.DownloadStarting += Starting;
            core.SourceChanged += SourceChanged;
            core.ContentLoading += ContentLoading;

            using var cancel = token.Register(() => Dispatcher.UIThread.Post(() => Fail(new OperationCanceledException(token))));

            try
            {
                await Evaluate("find");
                ensureCurrent();
                armed = true;
                await Evaluate("click");

                await completion.Task.WaitAsync(token);
                ensureCurrent();
                var length = await Task.Run(() => new FileInfo(download.FilePath).Length, token);
                if (length > maximum)
                    throw new IOException(
                        "The chat attachment exceeds the resource download limit.");

                await download.FinishAsync(token);
                ensureCurrent();
            }
            catch (OperationCanceledException error) when (cancellation.IsCancellationRequested == false)
            {
                throw new IOException(
                    "The named chat attachment did not finish downloading within two minutes. Keep its download available and retry.", error);
            }
            finally
            {
                CancelOperation();
                if (operation != null && terminal.Task.IsCompleted == false)
                {
                    try { await terminal.Task.WaitAsync(TimeSpan.FromSeconds(3)); }
                    catch { /* Browser teardown can remove the terminal event; staging cleanup remains owned. */ }
                }
                core.PermissionRequested -= PermissionRequested;
                core.DownloadStarting -= Starting;
                core.SourceChanged -= SourceChanged;
                core.ContentLoading -= ContentLoading;
                if (armed && operation == null)
                    lease.RetainCancelledClick();
                else
                    lease.Dispose();
                if (operation != null)
                {
                    operation.BytesReceivedChanged -= Monitor;
                    operation.StateChanged -= Monitor;
                }

                try { await Evaluate("stop", CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2)); }
                catch { /* Navigation destroys the isolated selection state. */ }
            }

            async Task Evaluate(string mode, CancellationToken? selected = null)
            {
                if (mode != "stop")
                    ensureCurrent();

                var options = new Dictionary<string, object>
                {
                    ["expression"] = "(" + ResourceAttachmentScript.Script + ")(" + JsonSerializer.Serialize(new { mode, id, filename }) + ")",
                    ["contextId"] = contextId,
                    ["awaitPromise"] = true,
                    ["returnByValue"] = true,
                    ["userGesture"] = true
                };

                var result = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(options)).WaitAsync(selected
                    ?? token);

                using var parsed = JsonDocument.Parse(result);
                if (parsed.RootElement.TryGetProperty("exceptionDetails", out _)
                    || parsed.RootElement.GetProperty("result").TryGetProperty("value", out var value) == false)
                    throw new IOException(
                        "Studio could not inspect this chat attachment's download control.");
                if (value.GetProperty("ok").GetBoolean() == false)
                    throw new IOException(value.GetProperty("error").GetString()
                        ?? "The named chat attachment is unavailable. Retry this delivery.");
            }
        }
    }
}
