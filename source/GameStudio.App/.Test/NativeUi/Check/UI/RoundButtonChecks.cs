using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class RoundButtonChecks
    {
        public static void Run()
        {
            var assembly = Assembly.Load("GameStudio.App");
            var icons = assembly.GetType("GameStudio.App.StudioIcons")!;
            var factory = icons.GetMethod("RoundButton", BindingFlags.Public | BindingFlags.Static)!;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(8) };
            foreach (var name in new[] { "Expand", "Refresh", "Sound", "Muted" })
            {
                var data = (string)icons.GetField(name)!.GetRawConstantValue()!;
                row.Children.Add((Button)factory.Invoke(null, new object[] { data, name })!);
            }
            var closeFactory = icons.GetMethod("CloseButton", BindingFlags.Public | BindingFlags.Static)!;
            foreach (var size in new[] { 24d, 26d, 30d, 32d })
                row.Children.Add((Button)closeFactory.Invoke(null, new object[] { Brushes.LightSteelBlue, size, 14d })!);

            var window = new Window { Width = 320, Height = 56, Content = row, Background = new SolidColorBrush(Color.Parse("#0B1525")), ShowActivated = false, Position = new PixelPoint(-3000, 20) };
            var states = new Dictionary<string, object>();
            window.Show();

            try
            {
                foreach (var state in new[] { "normal", "hover", "pressed", "disabled" })
                {
                    foreach (var button in row.Children.OfType<Button>())
                    {
                        button.IsEnabled = state != "disabled";
                        ((IPseudoClasses)button.Classes).Set(":pointerover", state is "hover" or "pressed");
                        ((IPseudoClasses)button.Classes).Set(":pressed", state == "pressed");
                    }

                    Program.Pump(Task.Delay(220));
                    foreach (var button in row.Children.OfType<Button>())
                    {
                        var path = ((Control)button.Content!).GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().First();
                        var centre = path.TranslatePoint(path.RenderedGeometry!.Bounds.Center, button)!.Value;
                        if (Math.Abs(centre.X - button.Bounds.Width / 2) > 0.05 || Math.Abs(centre.Y - button.Bounds.Height / 2) > 0.05)
                            throw new InvalidOperationException("Button SVG is off centre in state " + state + ": " + centre);
                    }
                    var first = row.Children.OfType<Button>().First();
                    var presenter = first.GetVisualDescendants().OfType<ContentPresenter>().First(item => item.Name == "PART_ContentPresenter");
                    states[state] = new { width = first.Bounds.Width, height = first.Bounds.Height, background = presenter.Background?.ToString(), border = presenter.BorderBrush?.ToString(), backgroundOpacity = presenter.Background?.Opacity, borderOpacity = presenter.BorderBrush?.Opacity };
                    using var image = new RenderTargetBitmap(new PixelSize(320, 56));
                    image.Render(window);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "round-native-" + state + ".png"));
                }

                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "round-native.json"), JsonSerializer.Serialize(states));
                Console.WriteLine(JsonSerializer.Serialize(states));
                Console.WriteLine("PASS Round and close SVGs stay centred in all four states and all four close-button sizes.");
            }
            finally
            {
                window.Close();
            }
        }
    }
}
