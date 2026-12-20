using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GameStudio.Engine;
using SkiaSharp;

namespace GameStudio.App
{
    internal sealed class ResourceThumbnailView : Border
    {
        private static readonly SemaphoreSlim Loads = new(2, 2);
        private readonly ResourceBundleDto _bundle;
        private readonly Control _fallback;
        private readonly bool _loadPreview;
        private readonly int _decodeLimit;
        private CancellationTokenSource? _loading;
        private Bitmap? _bitmap;

        public ResourceThumbnailView(ResourceBundleDto bundle, bool loadPreview = true, double width = double.NaN, double height = double.NaN, Control? fallback = null)
        {
            _bundle = bundle
                ?? throw new ArgumentNullException(nameof(bundle));

            _decodeLimit = double.IsNaN(width)
                ? 256
                : 160;

            var file = bundle.Files.Count == 0
                ? null
                : bundle.Files[0];

            var typeIcon = FallbackIcon(file?.MediaType, file?.Name);

            var colour = StudioTheme.Brush("#9AC8DF");

            var pair = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };

            pair.Children.Add(StudioIcons.Create(StudioIcons.ResourceTiles, colour, 30));
            pair.Children.Add(StudioIcons.Create(typeIcon, colour, 30));
            // Scale both glyphs and their breathing room as a single unit.
            var canvas = new Border { Width = 96, Height = 64, Child = pair };

            _fallback = fallback
                ?? new Viewbox { Child = canvas, Stretch = Stretch.Uniform };

            _loadPreview = loadPreview;
            base.Width = width;
            base.Height = height;
            base.CornerRadius = new CornerRadius(8);
            base.Background = StudioTheme.Brush("#0B1625");
            base.ClipToBounds = true;
            ResetArtwork();

            base.AttachedToVisualTree += async (_, _) =>
            {
                if (_loadPreview == false)
                    return;
                _loading = new CancellationTokenSource();
                await LoadAsync(_loading.Token);
            };

            base.DetachedFromVisualTree += (_, _) =>
            {
                _loading?.Cancel();
                _loading?.Dispose();
                _loading = null;
                ResetArtwork();
                _bitmap?.Dispose();
                _bitmap = null;
            };
        }

        private async Task LoadAsync(CancellationToken cancellation)
        {
            var admitted = false;

            try
            {
                await Loads.WaitAsync(cancellation);
                admitted = true;
                var bytes = await new ResourcePreviewStore(_bundle).ReadThumbnailAsync(cancellation);
                if (bytes == null)
                    return;

                var bitmap = await Task.Run(() =>
                {
                    using var data = SKData.CreateCopy(bytes);

                    using var codec = SKCodec.Create(data)
                        ?? throw new InvalidDataException("The resource thumbnail is not a supported image.");

                    var width = codec.Info.Width;
                    var height = codec.Info.Height;
                    if (width < 1 || height < 1 || width > 16384 || height > 16384 || (long)width * height > 64000000)
                        throw new InvalidDataException("The resource thumbnail dimensions exceed the preview limit.");
                    using var input = new MemoryStream(bytes);

                    return width >= height
                        ? Bitmap.DecodeToWidth(input, Math.Min(_decodeLimit, width))
                        : Bitmap.DecodeToHeight(input, Math.Min(_decodeLimit, height));
                }, cancellation);

                if (cancellation.IsCancellationRequested)
                {
                    bitmap.Dispose();

                    return;
                }
                _bitmap?.Dispose();
                _bitmap = bitmap;
                var image = new Image { Source = bitmap, Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
                base.Child = image;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
                or NotSupportedException or InvalidOperationException or System.Text.Json.JsonException or OperationCanceledException or NullReferenceException)
            {
                // The decoder can also report damaged input as NullReferenceException; keep the type icon.
            }
            finally
            {
                if (admitted)
                    Loads.Release();
            }
        }

        internal static string FallbackIcon(string? mediaType, string? name)
            => mediaType switch
            {
                "text/plain" when string.Equals(Path.GetExtension(name), ".txt", StringComparison.OrdinalIgnoreCase) => StudioIcons.TextDocument,
                "text/plain" or "text/markdown" => "M5 2 H15 L20 7 V22 H5 Z M15 2 V7 H20 M8 11 H17 M8 15 H17 M8 19 H14",
                string media when media.StartsWith("audio/", StringComparison.Ordinal) => StudioIcons.Sound,
                "text/html" => StudioIcons.HtmlFile,
                "application/javascript" or "application/json" or "text/css" => StudioIcons.Code,
                string media when media.StartsWith("video/", StringComparison.Ordinal) => StudioIcons.VideoCamera,
                string media when media.StartsWith("image/", StringComparison.Ordinal) => StudioIcons.Landscape,
                _ when IsArchive(name) => StudioIcons.ArchiveFile,
                _ => StudioIcons.Package
            };

        private static bool IsArchive(string? name)
            => Path.GetExtension(name)?.ToLowerInvariant() is
                ".zip" or ".zipx" or ".7z" or ".rar" or ".tar" or ".gz" or ".tgz" or ".bz2" or ".tbz" or ".tbz2"
                or ".xz" or ".txz" or ".zst" or ".tzst" or ".lz" or ".lzma" or ".cab" or ".jar" or ".war";

        private void ResetArtwork()
            => base.Child = _fallback;
    }
}
