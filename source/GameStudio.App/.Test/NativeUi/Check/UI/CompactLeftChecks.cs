using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class CompactLeftChecks
    {
        private static int _checks;

        public static void Run()
        {
            var strip = (Control)Program.Create("AgentButtonStripView");
            var wrap = (WrapPanel)strip.GetType().GetProperty("Buttons")!.GetValue(strip)!;
            foreach (var name in new[] { "Meta AI", "Google AI Studio", "Arena", "Dola", "ChatGPT", "Claude", "Gemini", "Copilot", "DeepSeek", "Qwen", "Grok", "Kimi", "MiniMax", "Z.ai", "Mistral" })
                wrap.Children.Add(new Button { Content = name, Height = 34, Padding = new Thickness(12, 5) });

            var camera = new ToggleButton { IsChecked = true };
            var posting = (Border)Program.Create("PostingBarView", Program.Create("SourceContextView"), camera);
            var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Background = new SolidColorBrush(Color.Parse("#0B121D")) };
            grid.Children.Add(strip);
            var browser = new Border { Background = new SolidColorBrush(Color.Parse("#152638")), Margin = new Thickness(0, 8) };
            Grid.SetRow(browser, 1);
            grid.Children.Add(browser);
            Grid.SetRow(posting, 2);
            grid.Children.Add(posting);
            var window = new Window { Width = 900, Height = 500, Content = grid, ShowActivated = false, Position = new PixelPoint(-3000, 30) };
            window.Show();

            try
            {
                var scroller = strip.GetType().GetProperty("Scroller")!.GetValue(strip)!;
                var viewer = (ScrollViewer)scroller.GetType().GetProperty("Viewer")!.GetValue(scroller)!;
                var rail = (ScrollBar)scroller.GetType().GetProperty("Rail")!.GetValue(scroller)!;
                var activity = (Control)Program.Field(posting, "_startActivity");
                var request = (Control)posting.GetType().GetProperty("ResourceMode")!.GetValue(posting)!;
                var game = (Control)Program.Field(posting, "_game");
                var snap = (Control)posting.GetType().GetProperty("SnapshotPicker")!.GetValue(posting)!;
                var source = (Control)Program.Field(posting, "_source");
                var resources = (Control)posting.GetType().GetProperty("ResourcePicker")!.GetValue(posting)!;
                strip.GetType().GetMethod("Select")!.Invoke(strip, new object[] { wrap.Children.Last() });

                foreach (var width in new[] { 1400, 700, 500, 400, 340, 600, 1400 })
                {
                    window.Width = width;
                    Program.Pump(Task.Delay(90));
                    Check(strip.Bounds.Height <= 74.1, "Agent viewport is at most two complete 34-DIP rows");
                    var selected = wrap.Children.Last();
                    var point = selected.TranslatePoint(new Point(), viewer)!.Value;
                    Check(point.Y >= -0.1 && point.Y + selected.Bounds.Height <= viewer.Viewport.Height + 0.1,
                        "Selected last agent remains fully visible after resize to " + width);
                    Check(rail.IsVisible == (viewer.Extent.Height > viewer.Viewport.Height + 1), "Rail appears only on overflow");
                    if (rail.IsVisible)
                        Check(rail.Bounds.Width == 6 && rail.Orientation == Orientation.Vertical, "Vertical rail is permanently six DIPs");

                    Check(source.IsVisible == false && activity.IsVisible == false, "Source and manual Activity stay hidden after resizing");
                    Check(request.IsVisible == false, "Auto detect remains hidden at " + width);

                    foreach (var control in new[] { game, snap, resources })
                    {
                        var at = control.TranslatePoint(new Point(), posting)!.Value;
                        Check(at.X >= 0 && at.X + control.Bounds.Width <= posting.Bounds.Width + 0.1,
                            "Upload/action control stays within narrow posting bounds at " + width);
                        Check(at.Y + control.Bounds.Height <= posting.Bounds.Height + 0.1, "Posting controls fit below the prompt");
                    }

                    var bottom = new[] { game, snap, resources }.Max(control =>
                        control.TranslatePoint(new Point(), posting)!.Value.Y + control.Bounds.Height);

                    Check(Math.Abs(posting.Bounds.Height - bottom) < 0.2,
                        "Hidden Activity leaves no reserved lower row at " + width);
                    Save(window, "compact-left-" + width + ".png");
                }

                window.Width = 1400;
                Program.Pump(Task.Delay(80));
                var anchor = resources.TranslatePoint(new Point(), posting)!.Value;
                var modeType = posting.GetType().Assembly.GetType("GameStudio.App.PromptRequestModeEnum")!;
                foreach (var name in new[] { "Project", "PromptOnly" })
                {
                    posting.GetType().GetMethod("SetRequestMode")!.Invoke(posting, new[] { Enum.Parse(modeType, name) });
                    Program.Pump(Task.Delay(40));
                    Check(Math.Abs(resources.TranslatePoint(new Point(), posting)!.Value.X - anchor.X) < 0.1,
                        "Normal request anchor stays fixed for " + name);
                }

                strip.GetType().GetMethod("Select")!.Invoke(strip, new object[] { wrap.Children.First() });
                window.Width = 400;
                Program.Pump(Task.Delay(80));
                Check(viewer.Offset.Y < 1, "Selecting first agent returns it to view");
                var thumb = rail.GetVisualDescendants().OfType<Thumb>().Single();
                thumb.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragDeltaEvent, Vector = new Vector(0, 24) });
                Program.Pump(Task.Delay(60));
                Check(viewer.Offset.Y > 0, "Dragging the vertical thumb down scrolls down");
                Check(rail.Cursor?.ToString() == "Arrow" && thumb.Cursor?.ToString() == "Arrow", "Vertical rail and thumb use arrow cursors");
                foreach (var name in new[] { "Project", "PromptOnly" })
                {
                    posting.GetType().GetMethod("SetRequestMode")!.Invoke(posting, new[] { Enum.Parse(modeType, name) });
                    Program.Pump(Task.Delay(40));

                    var bottom = new[] { game, snap, resources }.Max(control =>
                        control.TranslatePoint(new Point(), posting)!.Value.Y + control.Bounds.Height);

                    Check(Math.Abs(posting.Bounds.Height - bottom) < 0.2,
                        "Compact request has no hidden Activity row for " + name);
                }
                source.IsVisible = true;
                activity.IsVisible = true;
                window.Width = 1400;
                Program.Pump(Task.Delay(80));
                Check(activity.Bounds.Width > 0 && source.Bounds.Width > 0,
                    "Retained Source and Activity controls still lay out when restored");
                window.Width = 400;
                Program.Pump(Task.Delay(80));
                var activityAt = activity.TranslatePoint(new Point(), posting)!.Value;
                var uploads = (Control)resources.Parent!;
                var uploadsAt = uploads.TranslatePoint(default, posting)!.Value;
                Check(Math.Abs(activityAt.X + activity.Bounds.Width - uploadsAt.X - uploads.Bounds.Width) < 0.1
                    && activityAt.Y >= uploadsAt.Y + uploads.Bounds.Height + 8,
                    "Restored compact Activity aligns below the attachment group");
                source.IsVisible = false;
                activity.IsVisible = false;
                Program.Pump(Task.Delay(80));
                posting.GetType().GetMethod("SetRequestMode")!.Invoke(posting, new[] { Enum.Parse(modeType, "Project") });
                Program.Pump(Task.Delay(60));
                Save(window, "compact-left-controls-400.png");
                viewer.Offset = new Vector(0, rail.Maximum);
                Program.Pump(Task.Delay(80));
                Check(viewer.Offset.Y > 0, "User can scroll away from selected agent without forced snap-back");
                wrap.Children.Clear();
                wrap.Children.Add(new Button { Content = "Single agent", Height = 34 });
                Program.Pump(Task.Delay(80));
                Check(strip.Bounds.Height <= 34.1 && rail.IsVisible == false, "One row has no blank second row or scrollbar");
                Console.WriteLine("PASS " + _checks + " compact agent/posting layout assertions.");
            }
            finally
            {
                window.Close();
            }
        }

        private static void Save(Window window, string filename)
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
            bitmap.Render(window);
            bitmap.Save(Path.Combine(AppContext.BaseDirectory, filename));
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            _checks++;
        }
    }
}
