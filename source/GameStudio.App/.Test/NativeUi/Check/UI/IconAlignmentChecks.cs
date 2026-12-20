using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace GameStudio.App.NativeUiTests
{
    internal static class IconAlignmentChecks
    {
        public static void Run()
        {
            var icons = Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioIcons")!;
            var fields = icons.GetFields().Where(field => field.IsLiteral && field.FieldType == typeof(string)).ToArray();
            var catalogue = new StackPanel { Spacing = 4, Background = new SolidColorBrush(Color.Parse("#0B121D")) };

            var window = new Window { Width = 1100, Height = fields.Length * 40 + 120, ShowActivated = false,
                Position = new PixelPoint(-3000, 30), Background = new SolidColorBrush(Color.Parse("#0B121D")), Content = catalogue };

            var failures = 0;

            window.Show();

            try
            {
                foreach (var field in fields)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Height = 36 };
                    row.Children.Add(new TextBlock { Text = field.Name, Width = 130, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
                    foreach (var size in new[] { 11.0, 12, 14, 15, 16, 17, 20, 24, 32 })
                    {
                        var glyph = (Control)icons.GetMethod("Create")!.Invoke(null, new object[] { field.GetRawConstantValue()!, Brushes.White, size })!;
                        var cell = new Border { Width = 48, Height = 36, Child = glyph };
                        row.Children.Add(cell);
                    }
                    catalogue.Children.Add(row);
                }
                Program.Pump(Task.Delay(80));
                catalogue.Measure(new Size(1100, double.PositiveInfinity));
                catalogue.Arrange(new Rect(0, 0, 1100, fields.Length * 40));
                foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
                {
                    foreach (var row in catalogue.Children.OfType<StackPanel>())
                    {
                        var name = ((TextBlock)row.Children[0]).Text;
                        foreach (var cell in row.Children.OfType<Border>())
                        {
                            using var bitmap = new RenderTargetBitmap(new PixelSize((int)(48 * scale), (int)(36 * scale)), new Vector(96 * scale, 96 * scale));
                            bitmap.Render(cell);
                            using var stream = new MemoryStream();
                            bitmap.Save(stream);
                            stream.Position = 0;
                            using var pixels = SKBitmap.Decode(stream);
                            var left = pixels.Width;
                            var top = pixels.Height;
                            var right = -1;
                            var bottom = -1;
                            for (var y = 0; y < pixels.Height; y++)
                            {
                                for (var x = 0; x < pixels.Width; x++)
                                {
                                    if (pixels.GetPixel(x, y).Alpha < 64)
                                        continue;
                                    left = Math.Min(left, x);
                                    right = Math.Max(right, x);
                                    top = Math.Min(top, y);
                                    bottom = Math.Max(bottom, y);
                                }
                            }
                            var dx = (left + right + 1 - pixels.Width) / 2.0;
                            var dy = (top + bottom + 1 - pixels.Height) / 2.0;
                            if (right < 0 || Math.Abs(dx) > 0.5 || Math.Abs(dy) > 0.5)
                            {
                                Console.WriteLine($"FAIL {name} size {cell.Child!.Width} scale {scale}: painted centre {dx},{dy}");
                                failures++;
                            }
                        }
                    }
                }
                using var sheet = new RenderTargetBitmap(new PixelSize(1100, fields.Length * 40));
                sheet.Render(catalogue);
                sheet.Save(Path.Combine(AppContext.BaseDirectory, "icon-catalogue.png"));
                CheckNewGameIcons(window, icons);
                CheckPatchFormat(window, icons.Assembly);
                if (failures > 0)
                    throw new InvalidOperationException($"{failures} icon raster alignment failures.");
                Console.WriteLine($"PASS {fields.Length} glyphs at nine sizes and four display scales; painted bounds centred within half a physical pixel.");
            }
            finally
            {
                window.Close();
            }
        }

        private static void CheckPatchFormat(Window window, Assembly app)
        {
            // Match the font inherited by both controls in MainWindowView.
            window.FontFamily = new FontFamily("Segoe UI");
            var rows = new StackPanel { Background = new SolidColorBrush(Color.Parse("#15283E")), Spacing = 12, Width = 220, Height = 84 };
            foreach (var (view, method) in new[] { ("AgentManagerView", "PatchFormatHeading"), ("HistoryDetailsView", "PatchFormatLabel") })
            {
                var factory = app.GetType("GameStudio.App." + view)!.GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!;
                rows.Children.Add(new Border { Child = (Control)factory.Invoke(null, null)!, Padding = new Thickness(10, 6) });
            }
            window.Content = rows;
            Program.Pump(Task.Delay(100));
            if (ComposedAlignmentChecks.Audit(rows, "patch-format") != 0)
                throw new InvalidOperationException("Patch format labels are misaligned.");
        }

        private static void CheckNewGameIcons(Window window, Type icons)
        {
            var rows = new StackPanel { Background = new SolidColorBrush(Color.Parse("#0B121D")), Spacing = 12 };
            window.Content = rows;
            window.Width = 800;
            window.Height = 260;
            foreach (var name in new[] { "Add", "CreateGame" })
            {
                var path = icons.GetField(name)!.GetRawConstantValue()!;
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new TextBlock { Text = name, Foreground = Brushes.White, Width = 110, VerticalAlignment = VerticalAlignment.Center });
                foreach (var size in new[] { 14.0, 16, 17, 20, 24, 32, 48 })
                {
                    var cell = new StackPanel();
                    cell.Children.Add(new TextBlock { Text = size + " DIP", Foreground = Brushes.LightSlateGray, HorizontalAlignment = HorizontalAlignment.Center });
                    var glyph = (Control)icons.GetMethod("Create")!.Invoke(null, new object[] { path, Brushes.LightSteelBlue, size })!;
                    var square = new Border { Width = 80, Height = 80, Child = glyph };
                    cell.Children.Add(square);
                    row.Children.Add(cell);
                }
                rows.Children.Add(row);
            }
            rows.Measure(new Size(800, 260));
            rows.Arrange(new Rect(0, 0, 800, 260));
            foreach (var row in rows.Children.OfType<StackPanel>())
            {
                foreach (var cell in row.Children.OfType<StackPanel>())
                {
                    var square = cell.Children.OfType<Border>().Single();
                    using var image = new RenderTargetBitmap(new PixelSize(80, 80));
                    image.Render(square);
                    using var bytes = new MemoryStream();
                    image.Save(bytes);
                    bytes.Position = 0;
                    using var pixels = SKBitmap.Decode(bytes);
                    var left = 80;
                    var right = -1;
                    for (var y = 0; y < 80; y++)
                    {
                        for (var x = 0; x < 80; x++)
                        {
                            if (pixels.GetPixel(x, y).Alpha < 128)
                                continue;
                            left = Math.Min(left, x);
                            right = Math.Max(right, x);
                        }
                    }
                    if (Math.Abs(InkCentre(pixels, 0, 80) - 40) > 0.5 || Math.Abs((left + right + 1) / 2.0 - 40) > 0.5)
                        throw new InvalidOperationException("New/Create game icon has off-centre painted content.");
                }
            }
            using var gallery = new RenderTargetBitmap(new PixelSize(800, 260));
            gallery.Render(rows);
            gallery.Save(Path.Combine(AppContext.BaseDirectory, "new-game-icons.png"));
            Console.WriteLine("PASS New game and Create game icon ink centred on both axes at 14/16/17/20/24/32/48 DIPs.");
        }

        private static double InkCentre(SKBitmap pixels, int left, int right, int bottomLimit = int.MaxValue)
        {
            var top = pixels.Height;
            var bottom = -1;
            for (var y = 0; y < Math.Min(pixels.Height, bottomLimit); y++)
            {
                for (var x = left; x < right; x++)
                {
                    if (pixels.GetPixel(x, y).Alpha < 128)
                        continue;
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
            if (bottom < 0)
                throw new InvalidOperationException("Expected icon or caption did not render.");

            return (top + bottom + 1) / 2.0;
        }
    }
}
