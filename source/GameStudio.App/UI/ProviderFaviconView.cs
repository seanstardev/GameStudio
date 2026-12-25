using System;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace GameStudio.App
{
    internal sealed class ProviderFaviconView : Grid, IDisposable
    {
        private readonly Control _fallback = StudioIcons.Create("M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 M3 12 L21 12 M12 3 C6 7 6 17 12 21 C18 17 18 7 12 3", Brushes.LightSlateGray, 16);
        private readonly Image _image = new() { Width = 16, Height = 16, Stretch = Stretch.Uniform, IsVisible = false };
        private readonly CancellationTokenSource _lifetime;
        private Bitmap? _bitmap;
        private bool _closed;

        public ProviderFaviconView(HttpClient client, Uri provider, CancellationToken token)
            : this(client, provider, token, null)
        {
        }

        public ProviderFaviconView(HttpClient client, Uri provider, CancellationToken token, Uri? iconSource)
        {
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(provider);
            _lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            base.Width = base.Height = 16;
            base.Children.Add(_fallback);
            base.Children.Add(_image);
            if (token.IsCancellationRequested)
                return;

            var cached = ProviderFaviconCache.Create(provider, iconSource);
            if (cached != null)
            {
                ShowBitmap(cached);

                return;
            }

            _ = LoadAsync(client, provider, _lifetime.Token, iconSource);
        }

        public void Dispose()
        {
            if (_closed)
                return;

            _closed = true;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _image.Source = null;
            _bitmap?.Dispose();
            _bitmap = null;
        }

        private async Task LoadAsync(HttpClient client, Uri provider, CancellationToken token, Uri? iconSource)
        {
            var attempt = 0;
            while (token.IsCancellationRequested == false)
            {
                Bitmap? bitmap = null;

                try
                {
                    bitmap = ProviderFaviconCache.Create(provider, iconSource);
                    if (bitmap == null)
                    {
                        bitmap = await Task.Run(async () =>
                        {
                            var bytes = iconSource == null
                                ? await ProviderFaviconLoader.DownloadAsync(client, provider, token, CanDecode).ConfigureAwait(false)
                                : await ProviderFaviconLoader.DownloadImageAsync(client, iconSource, token).ConfigureAwait(false);

                            if (bytes == null)
                                return null;

                            using var stream = new MemoryStream(bytes);

                            return PrepareIcon(Bitmap.DecodeToWidth(stream, 32));
                        }, token).ConfigureAwait(false);
                        if (bitmap != null)
                            ProviderFaviconCache.Store(provider, iconSource, bitmap);
                    }

                    if (bitmap != null)
                    {
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            if (_closed || token.IsCancellationRequested)
                                return;

                            ShowBitmap(bitmap);
                            bitmap = null;
                        });

                        return;
                    }
                }
                catch (Exception error)
                {
                    // Artwork failures do not interfere with navigation. Retry while this view lives.
                    System.Diagnostics.Trace.WriteLine("Agent icon " + provider.IdnHost + ": " + error.GetType().Name);
                }
                finally
                {
                    bitmap?.Dispose();
                }

                try
                {
                    var delay = attempt++ == 0
                        ? TimeSpan.FromSeconds(3)
                        : TimeSpan.FromMinutes(1);

                    await Task.Delay(delay, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        private static Bitmap PrepareIcon(Bitmap original)
        {
            if (StudioIcons.AdjustAgentIcons == false || original.PixelSize.Height > 256)
                return original;

            WriteableBitmap? adjusted = null;
            try
            {
                adjusted = new WriteableBitmap(original.PixelSize, original.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
                using (var frame = adjusted.Lock())
                {
                    original.CopyPixels(frame, AlphaFormat.Premul);
                    var pixels = new byte[frame.RowBytes * frame.Size.Height];
                    Marshal.Copy(frame.Address, pixels, 0, pixels.Length);
                    if (FaviconContrast.InvertIfDark(pixels, frame.Size.Width, frame.RowBytes,
                        StudioIcons.AgentIconMinAlpha, StudioIcons.AgentIconMaxChannel, StudioIcons.AgentIconMaxSpread) == false)
                        return original;

                    Marshal.Copy(pixels, 0, frame.Address, pixels.Length);
                }

                original.Dispose();
                var result = adjusted;
                adjusted = null;
                return result;
            }
            catch (NotSupportedException)
            {
                return original;
            }
            finally
            {
                adjusted?.Dispose();
            }
        }

        private static bool CanDecode(byte[] bytes)
        {
            try
            {
                using var stream = new MemoryStream(bytes, false);
                using var bitmap = Bitmap.DecodeToWidth(stream, 32);

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void ShowBitmap(Bitmap bitmap)
        {
            _bitmap = bitmap;
            _image.Source = bitmap;
            _fallback.IsVisible = false;
            _image.IsVisible = true;
        }
    }
}
