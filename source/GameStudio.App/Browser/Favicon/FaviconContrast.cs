using System;

namespace GameStudio.App
{
    /// <summary>Adjusts only uniformly dark, neutral artwork on Studio's dark surfaces.</summary>
    internal static class FaviconContrast
    {
        // Premultiplied RGBA or BGRA. Compare in alpha space to avoid unpremultiplication.
        internal static bool InvertIfDark(Span<byte> pixels, int width, int stride, int minAlpha, int maxChannel, int maxSpread)
        {
            var visible = false;
            for (var row = 0; row < pixels.Length; row += stride)
            {
                for (var i = row; i < row + width * 4; i += 4)
                {
                    var alpha = pixels[i + 3];
                    if (alpha < minAlpha || alpha == 0)
                        continue;

                    var high = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2]));
                    var low = Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2]));
                    if (high * 255 > maxChannel * alpha || (high - low) * 255 > maxSpread * alpha)
                        return false;

                    visible = true;
                }
            }

            if (visible == false)
                return false;

            for (var row = 0; row < pixels.Length; row += stride)
            {
                for (var i = row; i < row + width * 4; i += 4)
                {
                    var alpha = pixels[i + 3];
                    pixels[i] = (byte)(alpha - pixels[i]);
                    pixels[i + 1] = (byte)(alpha - pixels[i + 1]);
                    pixels[i + 2] = (byte)(alpha - pixels[i + 2]);
                }
            }

            return true;
        }
    }
}
