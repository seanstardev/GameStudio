using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using SkiaSharp;

namespace GameStudio.App
{
    // Cached still-image software shader. It avoids the pinned Skia runtime-effect native JIT.
    internal static class CheckpointScreenshotShader
    {
        internal static byte[] Render(byte[] png)
        {
            ArgumentNullException.ThrowIfNull(png);

            using var decoded = SKBitmap.Decode(png)
                ?? throw new InvalidDataException(
                    "Checkpoint snap is not a readable image.");

            var scale = Math.Min(1.0, 1440.0 / Math.Max(decoded.Width, decoded.Height));

            var info = new SKImageInfo(Math.Max(2, (int)(decoded.Width * scale)), Math.Max(2, (int)(decoded.Height * scale)),
                SKColorType.Bgra8888, SKAlphaType.Unpremul);

            using var pixels = decoded.Resize(info, SKFilterQuality.High)
                ?? throw new InvalidDataException(
                    "Checkpoint snap could not be resized.");

            var input = new byte[checked(info.Width * info.Height * 4)];
            var output = new byte[input.Length];
            Marshal.Copy(pixels.GetPixels(), input, 0, input.Length);
            Parallel.For(0, info.Height, y => ShadeRow(input, output, info.Width, info.Height, y));
            using var shaded = new SKBitmap(info);
            Marshal.Copy(output, 0, shaded.GetPixels(), output.Length);
            using var pixmap = shaded.PeekPixels();
            using var encoded = pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1));

            return encoded.ToArray();
        }

        private static void ShadeRow(byte[] input, byte[] output, int width, int height, int y)
        {
            var py = (y + 0.5f) / height * 2 - 1;
            var radius = Math.Min(width, height) * 0.085f;
            var scan = 0.987f + 0.013f * MathF.Cos(y * MathF.PI);
            for (var x = 0; x < width; x++)
            {
                var px = (x + 0.5f) / width * 2 - 1;
                var sampleX = (px * (1 + 0.09f * py * py) + 1) * 0.5f * width - 0.5f;
                var sampleY = (py * (1 + 0.09f * px * px) + 1) * 0.5f * height - 0.5f;
                var qx = Math.Abs(sampleX + 0.5f - width * 0.5f) - (width * 0.5f - radius);
                var qy = Math.Abs(sampleY + 0.5f - height * 0.5f) - (height * 0.5f - radius);
                var edgeX = Math.Max(qx, 0);
                var edgeY = Math.Max(qy, 0);
                var distance = Math.Min(Math.Max(qx, qy), 0) + MathF.Sqrt(edgeX * edgeX + edgeY * edgeY) - radius;
                var t = Math.Clamp((distance + 0.75f) / 1.5f, 0, 1);
                var mask = 1 - t * t * (3 - 2 * t);
                if (mask <= 0)
                    continue;
                sampleX = Math.Clamp(sampleX, 0, width - 1.001f);
                sampleY = Math.Clamp(sampleY, 0, height - 1.001f);
                var shade = (1 - 0.10f * (px * px + py * py)) * scan;
                var left = (int)sampleX;
                var top = (int)sampleY;
                var fx = sampleX - left;
                var fy = sampleY - top;
                var offset = (y * width + x) * 4;
                var source = (top * width + left) * 4;
                for (var channel = 0; channel < 4; channel++)
                {
                    var upper = input[source + channel] * (1 - fx) + input[source + 4 + channel] * fx;
                    var lower = input[source + width * 4 + channel] * (1 - fx) + input[source + width * 4 + 4 + channel] * fx;
                    var value = upper * (1 - fy) + lower * fy;

                    var factor = channel == 3
                        ? mask
                        : shade;

                    output[offset + channel] = (byte)Math.Clamp(value * factor + 0.5f, 0, 255);
                }
            }
        }
    }
}
