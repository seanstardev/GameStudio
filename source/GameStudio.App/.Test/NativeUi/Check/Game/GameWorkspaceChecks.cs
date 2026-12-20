using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class GameWorkspaceChecks
    {
        public static void Run()
        {
            var tabs = (Control)Program.Create("GameTabsView");
            var actions = (Control)tabs.GetType().GetProperty("Actions")!.GetValue(tabs)!;
            var host = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            host.Children.Add(actions);
            Grid.SetRow(tabs, 1);
            host.Children.Add(tabs);

            var owner = new Window
            {
                Content = host, Width = 1400, Height = 600, Position = new PixelPoint(-3000, 30),
                ShowActivated = false, Background = new SolidColorBrush(Color.Parse("#0B121D"))
            };

            owner.Show();

            try
            {
                var assembly = tabs.GetType().Assembly;
                var tabType = assembly.GetType("GameStudio.App.ProjectTabDto")!;
                var values = Array.CreateInstance(tabType, 6);
                for (var index = 0; index < values.Length; index++)
                    values.SetValue(Activator.CreateInstance(tabType, "game-" + index, "A long game name " + index, index == 2, index == 3), index);

                values.SetValue(Activator.CreateInstance(tabType, "game-4", "A long game name 4", true, false, true), 4);

                tabs.GetType().GetMethod("Present")!.Invoke(tabs, new object[] { "game-5", values });
                tabs.GetType().GetMethod("SetEnabled")!.Invoke(tabs, new object[] { true });
                Program.Pump(Task.Delay(150));
                var headers = ((Panel)Program.Field(tabs, "_strip")).Children.OfType<Border>().ToArray();
                Check(headers.Length == 6, "Native game tabs retain one heading per game");
                foreach (var id in new[] { "NativeOpenGame", "NativeNewGame" })
                {
                    var action = actions.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == id);
                    var label = (Control)action.Content!;
                    var centre = label.TranslatePoint(new Point(label.Bounds.Width / 2, label.Bounds.Height / 2), action)!.Value;
                    Check(action.HorizontalContentAlignment == HorizontalAlignment.Center && Math.Abs(centre.X - action.Bounds.Width / 2) < 1,
                        "Game action contents are horizontally centred: " + id);
                }
                Check(headers.SelectMany(item => item.GetVisualDescendants()).OfType<Button>()
                    .All(item => item.Resources["ButtonBackgroundPointerOver"] == Brushes.Transparent),
                    "Game headings and their icon buttons have no hover highlight colour");

                Check(headers.Select(item => item.Bounds.Y).Distinct().Count() <= 2, "Tabs stay on a single row");
                Console.WriteLine("Header geometry " + string.Join("; ", headers.Select((header, index) => index + ":width=" + header.Bounds.Width
                    + ",cog=" + ((Grid)header.Child!).Children[1].IsVisible + ",close=" + ((Grid)header.Child!).Children[2].IsVisible)));
                Check(headers.Where((_, index) => index != 2 && index != 4).All(item => ((Grid)item.Child!).Children[1].IsVisible
                    && ((Grid)item.Child!).Children[2].IsVisible), "Wide ordinary tabs expose settings and close");
                Check(((Grid)headers[2].Child!).Children[1].IsVisible == false && ((Grid)headers[2].Child!).Children[2].IsVisible
                    && headers[2].GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "NEW"),
                    "Unread NEW badge retains its room by hiding settings before close");
                Check(headers[4].GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Fault")
                    && headers[4].GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "NEW") == false,
                    "Fault takes precedence when a tab has both unseen faults and ready updates");
                var wideScroll = (Control)Program.Field(tabs, "_scroll");
                var wideRail = (ScrollBar)wideScroll.GetType().GetProperty("Rail")!.GetValue(wideScroll)!;
                Check(wideRail.IsVisible == false, "Fitting headings do not show a scrollbar for rounding overflow");
                Save(owner, "native-game-tabs-wide.png");

                owner.Width = 800;
                Program.Pump(Task.Delay(100));
                Check(headers.All(item => ((Grid)item.Child!).Children[1].IsVisible == false
                    && ((Grid)item.Child!).Children[2].IsVisible), "Compression hides cog before close");
                Check(headers.SelectMany(item => item.GetVisualDescendants()).OfType<TextBlock>()
                    .Where(item => item.Text?.StartsWith("A long game name", StringComparison.Ordinal) == true)
                    .All(item => item.TextTrimming == TextTrimming.CharacterEllipsis), "Names use ellipsis while keeping complete tooltips");

                owner.Width = 440;
                Program.Pump(Task.Delay(100));
                Check(headers.All(item => ((Grid)item.Child!).Children[2].IsVisible == false), "Further compression hides close without stacking");
                var scroller = (Control)Program.Field(tabs, "_scroll");
                var rail = (ScrollBar)scroller.GetType().GetProperty("Rail")!.GetValue(scroller)!;
                var viewer = (ScrollViewer)scroller.GetType().GetProperty("Viewer")!.GetValue(scroller)!;
                Check(rail.IsVisible && rail.Height == 6 && rail.Bounds.Height == 6, "Overflow shows a fixed six-pixel scrollbar");
                Check(rail.Bounds.Y >= viewer.Bounds.Bottom, "The rail is below content, never over headings");
                rail.Value = rail.Maximum;
                Program.Pump(Task.Delay(40));
                Check(Math.Abs(viewer.Offset.X - rail.Maximum) < 1, "Scrollbar movement scrolls the content");
                viewer.Offset = default;
                Program.Pump(Task.Delay(40));
                Check(rail.Value == 0, "Content scrolling updates the rail");
                var thumb = rail.GetVisualDescendants().OfType<Thumb>().Single();
                thumb.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragDeltaEvent, Vector = new Vector(30, 0) });
                Program.Pump(Task.Delay(40));
                Check(viewer.Offset.X > 0, "Native thumb drag events move the content");
                var railHeight = rail.Bounds.Height;
                rail.RaiseEvent(new PointerEventArgs(InputElement.PointerEnteredEvent, rail, new Avalonia.Input.Pointer(1, PointerType.Mouse, true), rail,
                    new Point(3, 3), 0, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None));
                Program.Pump(Task.Delay(40));
                Check(rail.Bounds.Height == railHeight, "Hovering never expands the thin rail");
                tabs.GetType().GetMethod("RevealSelected", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(tabs, null);
                Program.Pump(Task.Delay(60));
                var selectedPosition = headers.Last().TranslatePoint(default, viewer)!.Value;
                Check(selectedPosition.X >= -1 && selectedPosition.X + headers.Last().Bounds.Width <= viewer.Bounds.Width + 1,
                    "The selected heading is brought into the visible scroll area");
                Save(owner, "native-game-tabs-compact.png");

                var called = "";
                tabs.GetType().GetEvent("ActionRequestedEvt")!.AddEventHandler(tabs, (Func<string, string, Task>)((action, id) =>
                {
                    called = action + ":" + id;

                    return Task.CompletedTask;
                }));

                var select = tabs.GetVisualDescendants().OfType<Button>()
                    .Single(item => AutomationProperties.GetAutomationId(item) == "GameTab-game-1");

                select.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(called == "select:game-1", "Tab actions carry the exact game identity");
                tabs.GetType().GetMethod("SetEnabled")!.Invoke(tabs, new object[] { false });
                called = "";
                select.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(called.Length == 0, "Busy controls reject even programmatic tab actions");

                var boardType = assembly.GetType("GameStudio.App.ActivityPresentationEnum")!;
                var board = (Control)Program.Create("ActivitiesView", Enum.Parse(boardType, "Board"));
                owner.Content = board;
                Program.Pump(Task.Delay(80));
                Check(board.GetVisualDescendants().Any(item => item.GetType().Name == "ThinScrollView"),
                    "Activity cards use the same reusable scroller underneath");
                ((IDisposable)board).Dispose();
                CheckDialog(owner);
                CheckFullscreen(owner);
            }
            finally
            {
                owner.Close();
            }
        }

        private static void CheckDialog(Window owner)
        {
            var iconType = Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioIcons")!;
            foreach (var item in new[]
            {
                ("New game", "CreateGame"),
                ("Open game", "OpenFolder"),
                ("Game settings", "Gear")
            })
            {
                var glyph = (string)iconType.GetField(item.Item2)!.GetRawConstantValue()!;
                var preview = (Window)Program.Create("GameDialogView", item.Item1, new TextBlock { Text = "Dialog content" }, (Func<bool>)(() => false), glyph);
                var opening = (Task)preview.GetType().GetMethod("ShowOwnedAsync")!.Invoke(preview, new object[] { owner })!;
                Program.Pump(Task.Delay(80));
                var label = preview.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == item.Item1);
                var row = (StackPanel)label.Parent!;
                var artwork = (Viewbox)row.Children[0];
                Check(artwork.Bounds.Width == 25 && artwork.Bounds.Right + 12 <= label.Bounds.Left + 0.1
                    && Math.Abs(artwork.Bounds.Center.Y - label.Bounds.Center.Y) < 1,
                    item.Item1 + " title places its matching icon left of and vertically centred with the text");
                Check(ComposedAlignmentChecks.Audit(preview, "dialog-" + item.Item2) == 0,
                    "The styled dialog caption aligns with its actual painted icon");
                Save(preview, "title-" + item.Item2 + ".png");
                preview.GetType().GetMethod("Complete")!.Invoke(preview, null);
                Program.Pump(opening);
            }

            var dirty = true;
            var content = new StackPanel { Spacing = 12 };
            content.Children.Add(new TextBlock { Text = "Rename game", FontWeight = FontWeight.SemiBold });
            content.Children.Add(new TextBox { Text = "Unsaved new name" });
            var dialog = (Window)Program.Create("GameDialogView", "Game settings", content, (Func<bool>)(() => dirty));
            dialog.GetType().GetProperty("ShowCloseButton")!.SetValue(dialog, false);
            var show = (Task)dialog.GetType().GetMethod("ShowOwnedAsync")!.Invoke(dialog, new object[] { owner })!;
            Program.Pump(Task.Delay(100));
            Check(dialog.IsVisible && dialog.Width == owner.ClientSize.Width, "Settings overlay covers the owner's client area");
            dialog.GetType().GetMethod("RequestClose", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(dialog, null);
            Check(dialog.IsVisible && ((TranslateTransform)Program.Field(dialog, "_motion")).X != 0, "Unsaved dismissal keeps the form and starts its attention shake");
            Program.Pump(Task.Delay(320));
            Check(((TranslateTransform)Program.Field(dialog, "_motion")).X == 0, "Shake ends with the form exactly aligned");
            Save(dialog, "native-game-settings-overlay.png");
            dialog.GetType().GetProperty("Busy")!.SetValue(dialog, true);
            dialog.GetType().GetMethod("Complete")!.Invoke(dialog, null);
            Check(dialog.IsVisible, "An admitted settings operation cannot be dismissed midway");
            dialog.GetType().GetProperty("Busy")!.SetValue(dialog, false);
            dialog.GetType().GetMethod("Complete")!.Invoke(dialog, null);
            Program.Pump(show);
            Check(dialog.IsVisible == false && dirty, "Explicit Cancel discards an unsaved form without changing its source data");

            dirty = false;
            dialog = (Window)Program.Create("GameDialogView", "Game settings", new TextBlock { Text = "No edits" }, (Func<bool>)(() => dirty));
            dialog.GetType().GetProperty("ShowCloseButton")!.SetValue(dialog, false);
            show = (Task)dialog.GetType().GetMethod("ShowOwnedAsync")!.Invoke(dialog, new object[] { owner })!;
            Program.Pump(Task.Delay(40));
            dialog.GetType().GetMethod("RequestClose", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(dialog, null);
            Program.Pump(show);
            Check(dialog.IsVisible == false, "Unchanged Game settings can be dismissed through the backdrop close path");
        }

        private static void CheckFullscreen(Window owner)
        {
            var outer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,18,*") };
            var area = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            var tabs = new Border { Height = 80 };
            var pages = new Grid();
            var page = new Grid { RowDefinitions = new RowDefinitions("*,18,120") };
            var game = new Border();
            var activity = new Border();
            Grid.SetRow(activity, 2);
            page.Children.Add(game);
            page.Children.Add(activity);
            pages.Children.Add(page);
            Grid.SetRow(pages, 1);
            area.Children.Add(tabs);
            area.Children.Add(pages);
            Grid.SetColumn(area, 2);
            outer.Children.Add(area);
            owner.Content = outer;
            var fullscreen = Program.Create("GameFullscreenView", page, game, new Control[] { tabs, activity }, area);
            fullscreen.GetType().GetMethod("SetFullscreen")!.Invoke(fullscreen, new object[] { true });
            Check(Grid.GetColumn(area) == 0 && Grid.GetColumnSpan(area) == 3 && tabs.IsVisible == false,
                "Nested native game chrome does not constrain fullscreen to the right pane");
            fullscreen.GetType().GetMethod("SetFullscreen")!.Invoke(fullscreen, new object[] { false });
            Check(Grid.GetColumn(area) == 2 && Grid.GetColumnSpan(area) == 1 && tabs.IsVisible,
                "Leaving fullscreen restores native tabs and layout");
        }

        private static void Save(Window window, string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
            image.Render(window);
            image.Save(Path.Combine(AppContext.BaseDirectory, name));
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
