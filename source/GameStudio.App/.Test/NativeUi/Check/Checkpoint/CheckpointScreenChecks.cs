using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using SkiaSharp;

namespace GameStudio.App.NativeUiTests
{
    internal static class CheckpointScreenChecks
    {
        internal static void Run(byte[] png, bool threeDimensional)
        {
            var render = Assembly.Load("GameStudio.App").GetType("GameStudio.App.CheckpointScreenshotShader")!
                .GetMethod("Render", BindingFlags.Static | BindingFlags.NonPublic)!;

            var original = png.ToArray();
            var clock = Stopwatch.StartNew();
            var first = (byte[])render.Invoke(null, new object[] { png })!;
            var cold = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            var second = (byte[])render.Invoke(null, new object[] { png })!;
            var warm = clock.Elapsed.TotalMilliseconds;
            using var image = SKBitmap.Decode(first);
            if (first.SequenceEqual(png) || first.SequenceEqual(second) == false || original.SequenceEqual(png) == false
                || image.GetPixel(0, 0).Alpha != 0 || image.GetPixel(image.Width / 2, image.Height / 2).Alpha < 200
                || Math.Max(image.Width, image.Height) > 1440)
                throw new InvalidOperationException(
                    "CRT shader must curve the screenshot, retain its source, and produce deterministic bounded transparent-corner pixels.");

            var prefix = threeDimensional
                ? "crt-3d-"
                : "crt-2d-";

            File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, prefix + "original.png"), png);
            File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, prefix + "processed.png"), first);
            Console.WriteLine("PASS CRT shader: " + image.Width + "x" + image.Height + "; cold " + cold.ToString("F1") + " ms; warm " + warm.ToString("F1") + " ms; source and alpha verified.");
        }
    }
}
