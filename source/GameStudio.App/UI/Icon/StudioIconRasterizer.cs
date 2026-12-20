using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace GameStudio.App
{
    // Keep fractional coverage until both Lanczos passes have finished.
    internal static class StudioIconRasterizer
    {
        internal static byte[] Render(DrawingImage logo, int size)
        {
            var width = checked(size * 2);
            using var source = new RenderTargetBitmap(new PixelSize(width, width));
            using (var context = source.CreateDrawingContext())
                context.DrawImage(logo, new Rect(source.Size));

            using var pixels = new SKBitmap(width, width, SKColorType.Bgra8888, SKAlphaType.Premul);
            source.CopyPixels(new PixelRect(source.PixelSize), pixels.GetPixels(), pixels.ByteCount, pixels.RowBytes);
            using var result = new SKBitmap(size, size, pixels.ColorType, pixels.AlphaType);
            var output = new byte[result.ByteCount];
            IconReduction.Reduce(pixels.GetPixelSpan(), output, size);
            Marshal.Copy(output, 0, result.GetPixels(), output.Length);
            using var pixmap = result.PeekPixels();
            using var png = pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1));

            return png.ToArray();
        }
    }
}
