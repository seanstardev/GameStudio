using System;
using System.Numerics;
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
        private static readonly float[] Weights = CreateWeights();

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
            Reduce(pixels.GetPixelSpan(), output, size);
            Marshal.Copy(output, 0, result.GetPixels(), output.Length);
            using var pixmap = result.PeekPixels();
            using var png = pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1));

            return png.ToArray();
        }

        private static void Reduce(ReadOnlySpan<byte> source, Span<byte> output, int size)
        {
            var width = 2 * size;
            var rows = new Vector4[width * size];

            for (var y = 0; y < width; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var sum = Vector4.Zero;
                    for (var tap = 0; tap < Weights.Length; tap++)
                    {
                        var column = Math.Clamp(2 * x + tap - 5, 0, width - 1);
                        var i = (y * width + column) * 4;
                        sum += Weights[tap] * new Vector4(source[i], source[i + 1], source[i + 2], source[i + 3]);
                    }
                    rows[y * size + x] = sum;
                }
            }

            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var sum = Vector4.Zero;
                    for (var tap = 0; tap < Weights.Length; tap++)
                    {
                        var row = Math.Clamp(2 * y + tap - 5, 0, width - 1);
                        sum += Weights[tap] * rows[row * size + x];
                    }

                    // Clamp ringing at transparent edges while preserving premultiplied alpha.
                    var i = (y * size + x) * 4;
                    var alpha = Math.Clamp(MathF.Round(sum.W), 0, 255);
                    output[i] = (byte)Math.Clamp(MathF.Round(sum.X), 0, alpha);
                    output[i + 1] = (byte)Math.Clamp(MathF.Round(sum.Y), 0, alpha);
                    output[i + 2] = (byte)Math.Clamp(MathF.Round(sum.Z), 0, alpha);
                    output[i + 3] = (byte)alpha;
                }
            }
        }

        private static float[] CreateWeights()
        {
            // At 2:1 every pixel centre lies halfway between source samples.
            // Lanczos3 covers three destination pixels on either side.
            var weights = new float[12];
            var total = 0f;
            for (var i = 0; i < weights.Length; i++)
            {
                var angle = Math.PI * (i - 5.5) / 2;
                weights[i] = (float)(Math.Sin(angle) / angle * Math.Sin(angle / 3) / (angle / 3));
                total += weights[i];
            }
            for (var i = 0; i < weights.Length; i++)
                weights[i] /= total;

            return weights;
        }
    }
}
