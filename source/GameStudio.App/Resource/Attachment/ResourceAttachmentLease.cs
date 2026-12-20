using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App
{
    // UI-thread lifetime: retain a cancelled click briefly, so a delayed download
    // cannot escape staging or be mistaken for a subsequent retry of the same file.
    internal sealed class ResourceAttachmentLease : IDisposable
    {
        private static readonly ConditionalWeakTable<CoreWebView2, HashSet<string>> Reservations = new();
        private readonly CoreWebView2 _core;
        private readonly string _filename;
        private DispatcherTimer? _timer;
        private bool _disposed;

        public ResourceAttachmentLease(CoreWebView2 core, string filename)
        {
            ArgumentNullException.ThrowIfNull(core);
            ArgumentException.ThrowIfNullOrWhiteSpace(filename);
            Dispatcher.UIThread.VerifyAccess();
            if (Reservations.GetValue(core, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(filename) == false)
                throw new IOException(
                    "A previous download of this attachment is still settling. Retry shortly.");

            _core = core;
            _filename = filename;
        }

        public static bool IsReserved(CoreWebView2 core, string filename)
            => Reservations.TryGetValue(core, out var reserved) && reserved.Contains(filename);

        public static string Filename(CoreWebView2DownloadStartingEventArgs args)
        {
            var filename = Path.GetFileName(args.ResultFilePath);
            if (ContentDispositionHeaderValue.TryParse(args.DownloadOperation.ContentDisposition, out var disposition))
            {
                filename = (disposition.FileNameStar
                    ?? disposition.FileName)?.Trim('"')
                    ?? filename;
            }

            return filename;
        }

        public void RetainCancelledClick()
        {
            if (_disposed || _timer != null)
                return;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
            _timer.Tick += Expired;
            _core.DownloadStarting += CancelLateDownload;
            _timer.Start();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            if (_timer != null)
            {
                _timer.Stop();
                _timer.Tick -= Expired;

                try { _core.DownloadStarting -= CancelLateDownload; }
                catch { /* Controller teardown already prevents further downloads. */ }
            }
            Reservations.GetValue(_core, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Remove(_filename);
        }

        private void CancelLateDownload(object? sender, CoreWebView2DownloadStartingEventArgs args)
        {
            if (string.Equals(Filename(args), _filename, StringComparison.OrdinalIgnoreCase) == false)
                return;

            args.Cancel = true;
            args.Handled = true;
            Dispose();
        }

        private void Expired(object? sender, EventArgs args)
        {
            Dispose();
        }
    }
}
