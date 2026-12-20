using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class RatingGeometryChecks
    {
        public static void Run()
        {
            var model = Program.Create("AgentRatingsModel");
            var view = (Control)Program.Create("AgentRatingsView", model);
            var set = model.GetType().GetMethod("Set")!;
            var categoryType = set.GetParameters()[1].ParameterType;
            foreach (var category in Enum.GetValues(categoryType))
                set.Invoke(model, new object[] { "fixture", category, 5 });
            view.GetType().GetMethod("ShowAgent")!.Invoke(view, new object[] { "fixture" });

            var owner = new Window
            {
                Content = new Border { Padding = new Thickness(12), Child = view },
                Width = 360, Height = 450, Position = new PixelPoint(-3000, 30), ShowActivated = false,
                Background = new SolidColorBrush(Color.Parse("#101C2C"))
            };

            owner.Show();

            try
            {
                foreach (var width in new[] { 180, 181, 182, 239, 240, 241, 333, 517 })
                {
                    owner.Width = width;
                    Program.Pump(Task.Delay(45));
                    foreach (var category in Enum.GetValues(categoryType))
                    {
                        var buttons = view.GetVisualDescendants().OfType<Button>()
                            .Where(button => AutomationProperties.GetAutomationId(button)?.StartsWith("AgentRating-" + category.ToString()!.ToLowerInvariant() + "-") == true)
                            .Where(button => (int)button.Tag! > 0).OrderBy(button => (int)button.Tag!).ToArray();

                        var widths = buttons.Select(button => button.Bounds.Width).ToArray();
                        var gaps = buttons.Zip(buttons.Skip(1), (left, right) => right.Bounds.Left - left.Bounds.Right).ToArray();
                        Require(widths.All(value => Math.Abs(value - widths[0]) < 0.00001)
                            && gaps.All(value => Math.Abs(value - gaps[0]) < 0.00001),
                            "Equal rating widths and gaps at window width " + width + " / " + category);
                        Require(Math.Abs(widths[0] * owner.RenderScaling - Math.Round(widths[0] * owner.RenderScaling)) < 0.00001,
                            "Rating widths use whole physical pixels");
                        Require(buttons.All(button => button.Margin == new Thickness(0)), "No asymmetric margins change the last cell");
                        var scale = (Grid)buttons[0].Parent!;
                        var reset = scale.Children.OfType<Button>().Single(button => Equals(button.Tag, 0));
                        var card = (Border)scale.Parent!.Parent!;
                        var left = buttons[0].TranslatePoint(default, card)!.Value.X;
                        var right = card.Bounds.Width - reset.TranslatePoint(new Point(reset.Bounds.Width, 0), card)!.Value.X;
                        Require(Math.Abs(left - right) <= 1, "First rank and question button have balanced outer card padding");
                    }
                }

                foreach (var reset in view.GetVisualDescendants().OfType<Button>().Where(button => Equals(button.Tag, 0)))
                {
                    var glyph = reset.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
                    var centre = glyph.TranslatePoint(glyph.RenderedGeometry!.Bounds.Center, reset)!.Value;
                    Require(Math.Abs(centre.X - reset.Bounds.Width / 2) < 0.0001
                        && Math.Abs(centre.Y - reset.Bounds.Height / 2) < 0.0001,
                        "Visible question glyph is exactly centred inside the circular reset");
                    Require(glyph.RenderedGeometry!.Bounds.Height >= 14, "Question glyph is larger than the former 14px font");
                }
                Require(view.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text is not "Unknown" && text.Text?.Contains("/5") != true),
                    "Ratings print no score or Unknown label");
                var red = view.GetVisualDescendants().OfType<Button>().First(button => AutomationProperties.GetAutomationId(button) == "AgentRating-availability-1");
                var green = view.GetVisualDescendants().OfType<Button>().First(button => AutomationProperties.GetAutomationId(button) == "AgentRating-availability-5");
                var redStops = ((LinearGradientBrush)red.Background!).GradientStops;
                var greenStops = ((LinearGradientBrush)green.Background!).GradientStops;
                Require(redStops.All(stop => stop.Color.R > 200 && stop.Color.G < 90 && stop.Color.B < 90)
                    && greenStops.All(stop => stop.Color.G > 140 && stop.Color.R < 70 && stop.Color.B < 110),
                    "Gradient endpoints stay proper saturated red and green");
                foreach (var rating in new[] { 0, 1, 3, 5 })
                {
                    set.Invoke(model, new object[] { "fixture", Enum.Parse(categoryType, "Availability"), rating });
                    view.GetType().GetMethod("ShowAgent")!.Invoke(view, new object[] { "fixture" });
                    Program.Pump(Task.Delay(20));
                    Require(red.Bounds.Width == green.Bounds.Width, "Changing the rating never changes cell width");
                }

                foreach (var width in new[] { 190, 360 })
                {
                    owner.Width = width;
                    Program.Pump(Task.Delay(50));
                    using var bitmap = new RenderTargetBitmap(new PixelSize(width, 450));
                    bitmap.Render(owner);
                    bitmap.Save(Path.Combine(AppContext.BaseDirectory, "rating-spectrum-" + width + ".png"));
                }
            }
            finally
            {
                owner.Close();
            }

            CheckNavigation();
        }

        private static void CheckNavigation()
        {
            var folder = System.IO.Path.Combine(AppContext.BaseDirectory, "navigation-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            var store = Program.Create("AgentCatalogStore", Path.Combine(folder, "Workspace"));
            var assembly = store.GetType().Assembly;
            var agents = Array.CreateInstance(assembly.GetType("GameStudio.App.AgentDefinitionDto")!, 0);
            var catalog = Program.Create("AgentCatalogDto", agents, Array.Empty<string>());
            store.GetType().GetMethod("Save")!.Invoke(store, new[] { catalog });
            var providers = (Control)Program.Create("AiBrowserTabsView", new Border(), store, Program.Create("AppSettings", Path.Combine(folder, "Workspace")));
            var owner = new Window { Content = providers, Width = 800, Height = 850, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            owner.Show();

            try
            {
                var navigation = (Grid)Program.Field(providers, "_navigation");
                var agentsPanel = (Control)Program.Field(providers, "_buttonPanel");
                var settings = (Button)Program.Field(providers, "_settings");
                var fullscreen = (Button)Program.Field(providers, "_browserFullscreen");
                foreach (var height in new[] { 50, 110, 150 })
                {
                    agentsPanel.MinHeight = height;
                    Program.Pump(Task.Delay(40));
                    var left = settings.TranslatePoint(new Point(16, 16), navigation)!.Value;
                    var right = fullscreen.TranslatePoint(new Point(16, 16), navigation)!.Value;
                    Require(Grid.GetColumn(settings) == 0 && Grid.GetColumn(fullscreen) == 2
                        && Math.Abs(left.Y - navigation.Bounds.Height / 2) < 0.001
                        && Math.Abs(right.Y - navigation.Bounds.Height / 2) < 0.001,
                        "Cog and fullscreen stay vertically centred at opposite sides of the AI navigation");
                    Require(navigation.Children.Count == 3 && navigation.Children.OfType<Button>().Count() == 2,
                        "Both placeholder controls are removed");
                }
            }
            finally
            {
                providers.GetType().GetMethod("CloseBrowsers")!.Invoke(providers, null);
                owner.Close();
            }
        }

        private static void Require(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
