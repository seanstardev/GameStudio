using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class AgentSettingsScrollChecks
    {
        internal static void Run()
        {
            var first = Program.Create("AgentDefinitionDto", "agent-0", "Agent 00", "favicon", "https://example.invalid/", "", false, "", Array.Empty<string>());
            var agents = Array.CreateInstance(first.GetType(), 48);
            for (var i = 0; i < agents.Length; i++)
                agents.SetValue(Program.Create("AgentDefinitionDto", "agent-" + i, "Agent " + i.ToString("00"), "favicon",
                    "https://example.invalid/", "", i >= 8, "", Array.Empty<string>()), i);
            var catalog = Program.Create("AgentCatalogDto", agents, Array.Empty<string>());
            var manager = (Control)Program.Create("AgentManagerView", catalog, null!);
            var window = new Window { Content = manager, Width = 930, Height = 800, Position = new PixelPoint(-2700, 30), ShowActivated = false };
            window.Show();

            try
            {
                var order = (Control)Program.Field(manager, "_order");
                var wrap = (Panel)Program.Field(order, "_buttons");
                var scroller = (Control)Program.Field(order, "_scroller");
                var viewer = (ScrollViewer)scroller.GetType().GetProperty("Viewer")!.GetValue(scroller)!;
                var rail = (ScrollBar)scroller.GetType().GetProperty("Rail")!.GetValue(scroller)!;
                var filter = (CheckBox)Program.Field(order, "_showDisabled");
                var hint = (TextBlock)Program.Field(order, "_hint");
                var name = (TextBox)Program.Field(manager, "_name");
                foreach (var width in new[] { 930, 410, 930 })
                {
                    window.Width = width;
                    filter.IsChecked = true;
                    Program.Pump(Task.Delay(100));
                    rail.Value = 0;
                    Program.Pump(Task.Delay(30));
                    var rowHeight = wrap.Children[0].Bounds.Height + wrap.Children[0].Margin.Top + wrap.Children[0].Margin.Bottom;
                    Check(Math.Abs(viewer.Viewport.Height - 4 * rowHeight) < 0.51, "Exactly four complete rows fit at " + width);

                    var visibleRows = wrap.Children.Where(button => button.IsVisible).Select(button => new
                    {
                        Top = button.TranslatePoint(default, viewer)!.Value.Y, Height = button.Bounds.Height
                    }).Where(row => row.Top >= -0.1 && row.Top + row.Height <= viewer.Viewport.Height + 0.1).Select(row => row.Top).Distinct().Count();

                    Check(visibleRows == 4 && rail.IsVisible && rail.Bounds.Width == 6, "The main-view slim rail exposes only four rows at " + width);
                    var hintY = hint.TranslatePoint(default, manager)!.Value.Y;
                    rail.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.End });
                    Program.Pump(Task.Delay(35));
                    Check(viewer.Offset.Y > 0 && name.Text == "Agent 00", "Keyboard scrolling reaches lower agents without selecting another agent");
                    Check(hint.TranslatePoint(default, manager)!.Value.Y == hintY
                        && Math.Abs(hint.Bounds.Center.X - order.Bounds.Width / 2) < 0.51,
                        "Checkbox and full-width centred hint stay outside the scrolling viewport");
                    manager.GetType().GetMethod("SelectAgent", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                        .Invoke(manager, new object[] { "agent-47" });
                    Program.Pump(Task.Delay(60));
                    var last = wrap.Children.OfType<Button>().Single(button => Equals(button.Tag, "agent-47"));
                    var lastY = last.TranslatePoint(default, viewer)!.Value.Y;
                    Check(lastY >= -0.1 && lastY + last.Bounds.Height <= viewer.Viewport.Height + 0.1,
                        "Selecting a lower agent reveals its complete row");
                    filter.IsChecked = false;
                    Program.Pump(Task.Delay(60));
                    Check(rail.IsVisible == false && viewer.Offset.Y == 0 && viewer.Viewport.Height <= 4 * rowHeight + 0.1,
                        "Filtering back to eight agents removes overflow and clamps the old offset");
                    // Keep the next iteration's selection deterministic without changing the catalog.
                    manager.GetType().GetMethod("SelectAgent", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                        .Invoke(manager, new object[] { "agent-0" });
                }

                filter.IsChecked = true;
                Program.Pump(Task.Delay(80));
                rail.Value = rail.Maximum - 42;
                Program.Pump(Task.Delay(25));
                var source = wrap.Children.OfType<Button>().First(button => button.TranslatePoint(default, viewer)!.Value.Y >= -0.1);
                var sourceId = (string)source.Tag!;
                var handle = source.GetVisualDescendants().OfType<Button>().Single();
                var pointer = new Avalonia.Input.Pointer(93, PointerType.Mouse, true);
                var start = handle.TranslatePoint(new Point(10, 10), window)!.Value;
                var end = viewer.TranslatePoint(new Point(viewer.Bounds.Width - 12, viewer.Bounds.Height - 15), window)!.Value;
                var pressed = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
                handle.RaiseEvent(new PointerPressedEventArgs(handle, pointer, window, start, 0, pressed, KeyModifiers.None, 1));
                handle.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, handle, pointer, window, end, 1, pressed, KeyModifiers.None));
                rail.Value = rail.Maximum;
                Program.Pump(Task.Delay(25));
                handle.RaiseEvent(new PointerReleasedEventArgs(handle, pointer, window, end, 2,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
                Program.Pump(Task.Delay(240));

                var ids = ((System.Collections.IEnumerable)Program.Field(manager, "_agents")).Cast<object>()
                    .Select(agent => (string)agent.GetType().GetProperty("Id")!.GetValue(agent)!).ToArray();

                Check(ids.Length == 48 && ids[^1] == sourceId, "Scrolling during a captured drag updates the insertion to the newly visible final row");
                window.UpdateLayout();
                var indicator = filter.GetVisualDescendants().OfType<Border>().Single(border => border.Width == 16);
                Check(indicator.Bounds.Width == 16 && indicator.Bounds.Height == 16
                    && ((Control)filter.Content!).TranslatePoint(default, filter)!.Value.X >= 23,
                    "The checkbox indicator and label keep their complete layout after scrolled reordering");
                using var bitmap = new RenderTargetBitmap(new PixelSize(930, 800));
                bitmap.Render(manager);
                bitmap.Save(Path.Combine(AppContext.BaseDirectory, "agent-settings-four-rows.png"));
                filter.IsChecked = false;
            }
            finally
            {
                window.Close();
                ((IDisposable)manager).Dispose();
            }
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
