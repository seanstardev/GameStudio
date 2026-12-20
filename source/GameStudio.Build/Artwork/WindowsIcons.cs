using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using GameStudio.App;
using SkiaSharp;
using static GameStudio.Build.BuildFiles;

namespace GameStudio.Build
{
    /// <summary>Renders the disc and transformed glyphs of the two Studio logo masters.</summary>
    internal static class WindowsIcons
    {
        private static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];

        internal static void Generate(string directory)
        {
            foreach (var name in new[] { "game-studio", "studio-explorer" })
            {
                var svg = XElement.Load(Assets + "/" + name + ".svg");
                var images = Sizes.Select(size => Render(svg, size)).ToArray();
                Write(Path.Combine(directory, name + ".ico"), Container(images));
                Write(Path.Combine(directory, name + ".png"), images[^1]);
            }
        }

        private static byte[] Container(byte[][] images)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)images.Length);

            // ICO encodes a 256-pixel dimension as zero. Each directory entry points at a complete PNG.
            var offset = 6 + 16 * images.Length;
            for (var i = 0; i < images.Length; i++)
            {
                var size = (byte)(Sizes[i] % 256);
                writer.Write(size);
                writer.Write(size);
                writer.Write((ushort)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(images[i].Length);
                writer.Write(offset);
                offset += images[i].Length;
            }

            foreach (var png in images)
                writer.Write(png);

            return stream.ToArray();
        }

        private static byte[] Render(XElement svg, int size)
        {
            var disc = svg.Elements().Single(item => (string?)item.Attribute("id") == "disc");
            var letters = svg.Elements().Single(item => (string?)item.Attribute("id") == "monogram");
            if ((string?)svg.Attribute("viewBox") != "0 0 1024 1024" || letters.Elements().Count() != 2)
                throw new InvalidDataException("Expected a Studio logo with two letters.");

            using var raster = new SKBitmap(size * 2, size * 2, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(raster);
            using var paint = new SKPaint { IsAntialias = true, Color = SKColor.Parse((string)disc.Attribute("fill")!) };
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(size * 2f / 1024);
            canvas.DrawCircle((float)disc.Attribute("cx")!, (float)disc.Attribute("cy")!, (float)disc.Attribute("r")!, paint);
            paint.Color = SKColor.Parse((string)letters.Attribute("fill")!);
            foreach (var letter in letters.Elements())
            {
                var transform = (string)letter.Attribute("transform")!;
                if (transform.StartsWith("matrix(") == false || transform.EndsWith(')') == false)
                    throw new InvalidDataException("Expected a matrix on each logo path.");

                var m = transform[7..^1].Split(',').Select(value => float.Parse(value, CultureInfo.InvariantCulture)).ToArray();
                if (m.Length != 6)
                    throw new InvalidDataException("Expected six matrix components.");

                using var shape = SKPath.ParseSvgPathData((string)letter.Attribute("d")!);
                shape.Transform(new SKMatrix(m[0], m[2], m[4], m[1], m[3], m[5], 0, 0, 1));
                canvas.DrawPath(shape, paint);
            }

            using var result = new SKBitmap(size, size, raster.ColorType, raster.AlphaType);
            var pixels = new byte[result.ByteCount];
            IconReduction.Reduce(raster.GetPixelSpan(), pixels, size);
            Marshal.Copy(pixels, 0, result.GetPixels(), pixels.Length);
            using var png = result.Encode(SKEncodedImageFormat.Png, 100);

            return png.ToArray();
        }
    }
}
