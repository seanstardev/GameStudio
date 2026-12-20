using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class CancelColourPreviewChecks
    {
        internal static void Run()
        {
            var app = Assembly.Load("GameStudio.App");
            var theme = app.GetType("GameStudio.App.StudioTheme")!;
            var styles = app.GetType("GameStudio.App.ActionButtonStyle")!;
            var icons = app.GetType("GameStudio.App.StudioIcons")!;
            var clear = (string)icons.GetField("Clear")!.GetRawConstantValue()!;
            var brush = (Func<string, IBrush>)(value => (IBrush)theme.GetMethod("Brush")!.Invoke(null, new object[] { value })!);
            var rows = new StackPanel { Spacing = 12 };
            var buttons = new List<Button>();
            rows.Children.Add(new TextBlock { Text = "Cancel / No · colour options", FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = brush("#DCE7F7") });
            var subtitle = new TextBlock { FontSize = 13, Foreground = brush("#9FB3CB") };
            rows.Children.Add(subtitle);
            var headings = Row();
            headings.Children.Add(new TextBlock { Text = "Palette", FontWeight = FontWeight.SemiBold, Foreground = brush("#DCE7F7") });
            var states = new[] { "Normal", "Hover", "Pressed" };
            for (var index = 0; index < states.Length; index++)
            {
                var title = new TextBlock { Text = states[index], Foreground = brush("#9FB3CB"), HorizontalAlignment = HorizontalAlignment.Center };
                Grid.SetColumn(title, index + 1);
                headings.Children.Add(title);
            }
            rows.Children.Add(headings);
            AddPalette("1 · Misty rose", "Alternative", new[] { "#FFE4E1", "#C89F9F", "#FFF0EE", "#EDCBC8", "#51363A" });
            AddPalette("2 · Theme default", "Applied in Studio", null);
            AddPalette("3 · Soft lilac", "Alternative", new[] { "#594C69", "#A79AB9", "#6C5E80", "#453B53", "#F5F5F5" });
            AddPalette("4 · Warm stone", "Alternative", new[] { "#514B49", "#A69A96", "#665E5A", "#3E3937", "#F5F5F5" });
            rows.Children.Add(new TextBlock { Text = "Applied style in context", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = brush("#DCE7F7"), Margin = new Thickness(0, 10, 0, 0) });
            var context = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 10 };
            context.Children.Add((Button)styles.GetMethod("CreateBack")!.Invoke(null, new object[] { "ColourPreviewBack" })!);
            var cancel = MakeButton("Cancel");
            styles.GetMethod("Neutral")!.Invoke(null, new object[] { cancel });
            Grid.SetColumn(cancel, 1);
            context.Children.Add(cancel);
            var save = MakeButton("Save changes", (string)icons.GetField("Save")!.GetRawConstantValue()!);
            styles.GetMethod("Green")!.Invoke(null, new object[] { save });
            Grid.SetColumn(save, 2);
            context.Children.Add(save);
            rows.Children.Add(context);
            rows.Children.Add(new TextBlock { Text = "Alternatives are render examples only. Dusty rose is the active shared style.", FontSize = 12, Foreground = brush("#9FB3CB") });
            var frame = new Border { Child = rows, Padding = new Thickness(28), Background = brush("#101E30") };
            var window = new Window { Content = frame, Width = 920, Height = 610, Position = new PixelPoint(-3000, 30), ShowActivated = false, FontFamily = new FontFamily("Segoe UI") };
            var checks = 0;

            try
            {
                window.Show();
                foreach (var name in (IEnumerable<string>)theme.GetProperty("Names")!.GetValue(null)!)
                {
                    theme.GetMethod("Select")!.Invoke(null, new object[] { name });
                    subtitle.Text = name + " theme · real Studio controls · normal, hover and pressed fills";
                    Program.Pump(Task.Delay(60));
                    foreach (var button in buttons.Append(cancel))
                    {
                        var presenter = button.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>()
                            .Single(item => item.TemplatedParent == button);

                        var fill = ((ISolidColorBrush)presenter.Background!).Color;
                        var ink = ((ISolidColorBrush)button.Foreground!).Color;

                        var contrast = (Math.Max(Luminance(fill), Luminance(ink)) + 0.05)
                            / (Math.Min(Luminance(fill), Luminance(ink)) + 0.05);

                        if (contrast < 4.5)
                            throw new InvalidOperationException(
                                "Cancel colour text contrast failed in " + name);
                        if (button.GetVisualDescendants().OfType<Path>().Any(path => path.Stroke is ISolidColorBrush stroke && stroke.Color != ink))
                            throw new InvalidOperationException(
                                "Cancel icon does not use the matching contrasting ink.");
                        checks++;
                    }
                    using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                    image.Render(window);
                    image.Save(System.IO.Path.Combine(AppContext.BaseDirectory, "cancel-options-" + name.ToLowerInvariant() + ".png"));
                }
                Console.WriteLine("PASS " + checks + " Cancel/No contrast and icon checks across all seven themes.");
            }
            finally
            {
                window.Close();
                theme.GetMethod("Select")!.Invoke(null, new object[] { "Default" });
            }

            Grid Row()
                => new() { ColumnDefinitions = new ColumnDefinitions("210,180,180,180"), ColumnSpacing = 12 };

            Button MakeButton(string title, string? symbol = null)
            {
                var label = icons.GetMethod("Label")!.Invoke(null, new object[] { title, symbol
                    ?? clear, 14d, 6d });

                return new Button { Content = label, MinWidth = 150 };
            }

            void AddPalette(string name, string status, string[]? palette)
            {
                var row = Row();
                var label = new StackPanel { Spacing = 5 };
                label.Children.Add(new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = brush("#DCE7F7") });
                label.Children.Add(new TextBlock { Text = status, FontSize = 11, Foreground = brush("#9FB3CB") });
                row.Children.Add(label);
                for (var index = 0; index < states.Length; index++)
                {
                    var button = MakeButton(index == 0
                        ? "Cancel"
                        : "No, keep game");

                    if (palette == null)
                        styles.GetMethod("Neutral")!.Invoke(null, new object[] { button });
                    else
                        styles.GetMethod("Apply", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null,
                            new object[] { button, palette[0], palette[1], palette[2], palette[3], palette[4] });
                    if (palette == null && index > 0)
                    {
                        var state = index == 1
                            ? ":pointerover"
                            : ":pressed";

                        ((IPseudoClasses)button.Classes).Set(state, true);
                    }
                    else if (index > 0)
                        button.Background = (IBrush)button.Resources["ButtonBackground" + (index == 1
                            ? "PointerOver"
                            : "Pressed")]!;
                    Grid.SetColumn(button, index + 1);
                    row.Children.Add(button);
                    buttons.Add(button);
                }
                rows.Children.Add(new Border { Child = row, Padding = new Thickness(12), CornerRadius = new CornerRadius(10), Background = brush("#142235") });
            }
        }

        private static double Luminance(Color colour)
        {
            static double Channel(byte channel)
            {
                var value = channel / 255d;

                return value <= 0.04045
                    ? value / 12.92
                    : Math.Pow((value + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Channel(colour.R) + 0.7152 * Channel(colour.G) + 0.0722 * Channel(colour.B);
        }
    }
}
