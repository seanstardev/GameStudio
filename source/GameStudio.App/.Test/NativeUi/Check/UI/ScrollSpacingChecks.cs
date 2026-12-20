using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class ScrollSpacingChecks
    {
        public static void Run()
        {
            var text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Text = string.Join('\n', Enumerable.Repeat(new string('x', 180), 30)) };
            var list = new ListBox { ItemsSource = Enumerable.Range(0, 50).Select(index => "Document " + index + " " + new string('x', 160)).ToArray() };

            foreach (var control in new Control[]
            {
                text,
                list
            })
            {
                ScrollViewer.SetHorizontalScrollBarVisibility(control, ScrollBarVisibility.Auto);
                ScrollViewer.SetVerticalScrollBarVisibility(control, ScrollBarVisibility.Auto);
            }

            var standalone = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new Border { Width = 1000, Height = 600, Background = Brushes.DarkSlateBlue }
            };

            var grid = new Grid { RowDefinitions = new RowDefinitions("*,*,*"), RowSpacing = 12, Margin = new Thickness(12) };
            grid.Children.Add(text);
            Grid.SetRow(list, 1);
            grid.Children.Add(list);
            Grid.SetRow(standalone, 2);
            grid.Children.Add(standalone);
            var window = new Window { Width = 620, Height = 640, Content = grid, Position = new PixelPoint(-3000, 40), ShowActivated = false };
            window.Show();

            try
            {
                Program.Pump(Task.Delay(200));
                var viewers = grid.GetVisualDescendants().OfType<ScrollViewer>().ToArray();
                if (viewers.Length < 3)
                    throw new InvalidOperationException(
                        "Scrollbar fixtures did not create their actual template viewers.");

                foreach (var viewer in viewers)
                {
                    if (viewer.AllowAutoHide)
                        throw new InvalidOperationException(
                            "A native template still enables overlay scrollbars.");

                    var presenter = viewer.GetVisualDescendants().OfType<ScrollContentPresenter>().First();
                    var corner = presenter.TranslatePoint(new Point(presenter.Bounds.Width, presenter.Bounds.Height), window)!.Value;
                    foreach (var bar in viewer.GetVisualDescendants().OfType<ScrollBar>().Where(bar => bar.IsVisible))
                    {
                        var edge = bar.TranslatePoint(default, window)!.Value;
                        if (bar.Orientation == Avalonia.Layout.Orientation.Vertical && corner.X > edge.X - 3.9
                            || bar.Orientation == Avalonia.Layout.Orientation.Horizontal && corner.Y > edge.Y + 1)
                        {
                            throw new InvalidOperationException(
                                "A scrollbar overlaps its content viewport.");
                        }
                    }
                }

                using var image = new RenderTargetBitmap(new PixelSize((int)grid.Bounds.Width, (int)grid.Bounds.Height));
                image.Render(grid);
                image.Save(Path.Combine(AppContext.BaseDirectory, "scrollbar-spacing.png"));
                Console.WriteLine("PASS TextBox, ListBox and standalone ScrollViewer reserve both scrollbar edges outside content.");
                VerifyPromptEdge(window);
                VerifyPromptSizing(window);
            }
            finally
            {
                window.Close();
            }
        }


        private static void VerifyPromptSizing(Window window)
        {
            foreach (var count in new[] { 1, 20 })
            {
                var model = Program.Create("PromptLibraryModel");
                var original = "First line\nSecond line\r\n" + string.Join(" ", Enumerable.Repeat("long preview content", 60));
                var prompts = Enumerable.Range(0, count).Select(index => index + " " + original).ToArray();

                foreach (var prompt in prompts)
                    model.GetType().GetMethod("Record")!.Invoke(model, new object[] { prompt });

                var entryType = model.GetType().Assembly.GetType("GameStudio.App.PromptEntryDto")!;
                var savedEntries = Array.CreateInstance(entryType, prompts.Length);
                for (var index = 0; index < prompts.Length; index++)
                    savedEntries.SetValue(Program.Create("PromptEntryDto", prompts[index], null!), index);

                Program.Set(model, "_saved", savedEntries);
                var input = new TextBox();
                var history = Program.Create("PromptHistoryView", input, model);
                history.GetType().GetMethod("RenderItems", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(history, null);

                foreach (var saved in new[] { false, true })
                {
                    var dropdown = Program.Field(history, saved
                        ? "_savedOpen"
                        : "_open");

                    var popup = (Popup)Program.Field(dropdown, "_popup");
                    var menu = popup.Child!;
                    popup.Child = null;
                    menu.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
                    window.Content = menu;
                    window.Width = 440;
                    window.Height = 740;
                    Program.Pump(Task.Delay(80));

                    var scroll = (ScrollViewer)Program.Field(history, saved
                        ? "_savedScroll"
                        : "_scroll");

                    var items = (StackPanel)scroll.Content!;
                    var rows = items.Children.OfType<Grid>().ToArray();
                    if (rows.Length != count || rows.Any(row => Math.Abs(row.Bounds.Height - 60) > 1))
                        throw new InvalidOperationException(
                            "Recent and Saved must use uniform 60px rows.");

                    foreach (var row in rows)
                    {
                        var button = row.Children.OfType<Button>().Single();
                        var preview = ((StackPanel)button.Content!).Children.OfType<TextBlock>().Last();
                        var actions = row.Children.OfType<StackPanel>().Single();
                        if (preview.MaxLines != 2 || preview.TextTrimming != TextTrimming.CharacterEllipsis
                            || preview.Text!.Contains('\n') || preview.Text.Contains('\r'))
                        {
                            throw new InvalidOperationException(
                                "Prompt previews must flatten newlines and trim to two lines.");
                        }

                        if (actions.Bounds.Height > row.Bounds.Height
                            || actions.Children.Any(action => action.Bounds.Bottom > row.Bounds.Height + 1))
                        {
                            throw new InvalidOperationException(
                                "Prompt actions must fit snugly within their row.");
                        }
                    }

                    var vertical = scroll.GetVisualDescendants().OfType<ScrollBar>().Single(bar => bar.Orientation == Avalonia.Layout.Orientation.Vertical);
                    if (count == 1 && (scroll.Bounds.Height > 61 || vertical.IsVisible))
                        throw new InvalidOperationException(
                            "A short prompt menu must fit content without an empty fixed-height region.");

                    if (count == 20 && (scroll.Bounds.Height < 500 || scroll.Bounds.Height > 561 || vertical.IsVisible == false))
                        throw new InvalidOperationException(
                            "A long prompt menu must remain tall and scroll within its height cap.");

                    if (vertical.Cursor?.ToString() != "Arrow"
                        || vertical.GetVisualDescendants().OfType<InputElement>().Any(control => control.Cursor?.ToString() == "Hand"))
                    {
                        throw new InvalidOperationException(
                            "Prompt scrollbars and their children must not inherit a hand cursor.");
                    }

                    rows[0].Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (input.Text != prompts[0])
                        throw new InvalidOperationException(
                            "Presentation normalization must preserve the original recalled prompt.");

                    using var image = new RenderTargetBitmap(new PixelSize((int)menu.Bounds.Width, (int)menu.Bounds.Height));
                    image.Render(menu);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "prompt-menu-" + saved + "-" + count + ".png"));
                }
            }

            Console.WriteLine("PASS Recent/Saved content sizing, tall scrolling, uniform two-line rows, snug actions, original recall and arrow scrollbars.");
        }

        private static void VerifyPromptEdge(Window window)
        {
            var model = Program.Create("PromptLibraryModel");
            for (var index = 0; index < 20; index++)
                model.GetType().GetMethod("Record")!.Invoke(model, new object[] { "Prompt " + index + ": " + new string('x', 160) });

            var history = Program.Create("PromptHistoryView", new TextBox(), model);
            history.GetType().GetMethod("RenderItems", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(history, null);
            var dropdown = Program.Field(history, "_open");
            var popup = (Popup)Program.Field(dropdown, "_popup");
            var menu = popup.Child!;
            popup.Child = null;
            window.Content = menu;
            window.Width = 450;
            window.Height = 740;
            Program.Pump(Task.Delay(100));
            var scroll = (ScrollViewer)Program.Field(history, "_scroll");
            scroll.ScrollToEnd();
            Program.Pump(Task.Delay(100));
            var items = (StackPanel)Program.Field(history, "_items");
            var newest = (Grid)items.Children[^1];
            var actions = newest.Children.OfType<StackPanel>().Single();
            var bar = scroll.GetVisualDescendants().OfType<ScrollBar>().Single(item => item.Orientation == Avalonia.Layout.Orientation.Vertical);
            var edge = bar.TranslatePoint(default, window)!.Value.X;

            foreach (var action in actions.Children)
            {
                if (action.TranslatePoint(new Point(action.Bounds.Width, 0), window)!.Value.X > edge - 5)
                    throw new InvalidOperationException(
                        "The Instructions scrollbar covers a prompt action.");
            }

            using var image = new RenderTargetBitmap(new PixelSize((int)menu.Bounds.Width, (int)menu.Bounds.Height));
            image.Render(menu);
            image.Save(Path.Combine(AppContext.BaseDirectory, "prompt-scrollbar-menu.png"));
            Console.WriteLine("PASS Overflowing Instructions menu keeps its X/save actions clear of the scrollbar.");
        }
    }
}
