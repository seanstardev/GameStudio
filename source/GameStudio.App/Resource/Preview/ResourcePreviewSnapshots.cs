using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Owns the snapshots used by resource previews until their readers finish.</summary>
    internal sealed class ResourcePreviewSnapshots : IAsyncDisposable
    {
        private readonly BrowserView _browser;
        private readonly ResourcePreviewStore _store;
        private readonly Action<Exception> _report;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private bool _ready;
        private bool _paused;
        private bool _closed;
        private int _generation;

        public ResourcePreviewSnapshots(BrowserView browser, ResourceBundleDto bundle, Action<Exception> report)
        {
            _browser = browser
                ?? throw new ArgumentNullException(nameof(browser));

            _store = new ResourcePreviewStore(bundle);

            _report = report
                ?? throw new ArgumentNullException(nameof(report));
        }

        public void SetLoading(bool loading)
        {
            _generation++;
            _ready = loading == false;
        }

        public void Resume()
            => _paused = false;

        public async Task CaptureAsync()
        {
            var generation = _generation;
            if (_ready == false || _paused || _closed)
                return;

            await _gate.WaitAsync();

            try
            {
                if (_ready == false || _paused || _closed || generation != _generation)
                    return;
                var png = await _browser.CaptureScreenshotAsync().WaitAsync(TimeSpan.FromSeconds(3));
                if (generation != _generation || _closed)
                    return;
                var icon = await Task.Run(() => Icon(png));
                if (generation != _generation || _closed)
                    return;

                await _store.SaveAsync(png, icon);
            }
            catch (Exception error)
            {
                _report(error);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task SuspendAsync(bool capture = true)
        {
            if (capture)
                await CaptureAsync();
            _paused = true;

            await _gate.WaitAsync();
            _gate.Release();
        }

        public async ValueTask DisposeAsync()
        {
            _closed = true;

            await _gate.WaitAsync();
            _gate.Release();
        }

        private static byte[] Icon(byte[] png)
        {
            if (png.Length < 24)
                throw new InvalidDataException("The resource preview did not return a PNG image.");
            var width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));
            var height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));
            using var input = new MemoryStream(png);

            using var bitmap = width >= height
                ? Bitmap.DecodeToWidth(input, Math.Min(256, width))
                : Bitmap.DecodeToHeight(input, Math.Min(256, height));

            using var output = new MemoryStream();
            bitmap.Save(output);

            return output.ToArray();
        }
    }
}
