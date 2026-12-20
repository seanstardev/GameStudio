using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class LowProfileScrollChecks
    {
        internal static void Run()
        {
            var prompt = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            var workspace = (Control)Program.Create("PromptWorkspaceView", prompt, Program.Create("PromptHistoryView", prompt));
            var code = new TextBox { AcceptsReturn = true, IsReadOnly = true, Text = string.Join('\n', Enumerable.Repeat(new string('x', 180), 60)) };
            var list = new ListBox { ItemsSource = Enumerable.Range(0, 50).Select(index => "Document " + index + " " + new string('x', 180)).ToArray() };
            foreach (var control in new Control[] { code, list })
            {
                ScrollViewer.SetHorizontalScrollBarVisibility(control, ScrollBarVisibility.Auto);
                ScrollViewer.SetVerticalScrollBarVisibility(control, ScrollBarVisibility.Auto);
            }

            var standalone = new ScrollViewer
            {
                Content = new Border { Width = 1600, Height = 900, Background = Brushes.DarkSlateBlue },
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            var combo = new ComboBox { ItemsSource = Enumerable.Range(0, 80).Select(index => "Choice " + index).ToArray(), SelectedIndex = 0, MaxDropDownHeight = 200 };
            var layout = new Grid { RowDefinitions = new RowDefinitions("2*,*,*,*,Auto"), RowSpacing = 8 };
            layout.Children.Add(workspace);
            Grid.SetRow(code, 1);
            layout.Children.Add(code);
            Grid.SetRow(list, 2);
            layout.Children.Add(list);
            Grid.SetRow(standalone, 3);
            layout.Children.Add(standalone);
            Grid.SetRow(combo, 4);
            layout.Children.Add(combo);
            var window = new Window { Content = layout, Width = 720, Height = 850, ShowActivated = false, Position = new PixelPoint(-2800, 30) };
            window.Show();

            try
            {
                foreach (var theme in new[] { "Default", "Midnight", "Forest", "Plum", "Ocean", "Copper", "Rose" })
                {
                    workspace.GetType().Assembly.GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { theme });
                    foreach (var width in new[] { 720, 480 })
                    {
                        window.Width = width;
                        prompt.Text = string.Join('\n', Enumerable.Range(0, 100).Select(index => "Prompt line " + index + " with editable wrapping text."));
                        Program.Pump(Task.Delay(80));
                        var promptBars = prompt.GetVisualDescendants().OfType<ScrollBar>().Where(bar => bar.IsVisible).ToArray();
                        Check(promptBars.Any(bar => bar.Orientation == Orientation.Vertical), "Multiline app prompt has its real vertical scroller");
                        foreach (var root in new Control[] { prompt, code, list, standalone })
                            Audit(root, theme + "/" + width + "/" + root.GetType().Name);
                        prompt.CaretIndex = prompt.Text.Length;
                        Program.Pump(Task.Delay(30));
                        Check(prompt.GetVisualDescendants().OfType<ScrollViewer>().First().Offset.Y > 0, "Caret movement still reveals the final prompt line");
                        using var bitmap = new RenderTargetBitmap(new PixelSize(width, 850));
                        bitmap.Render(window);
                        bitmap.Save(Path.Combine(AppContext.BaseDirectory, "low-profile-" + theme + "-" + width + ".png"));
                    }
                }
                foreach (var bar in standalone.GetVisualDescendants().OfType<ScrollBar>().Where(bar => bar.IsVisible))
                {
                    bar.Value = 0;
                    var page = bar.GetVisualDescendants().OfType<RepeatButton>().Single(button => button.Name == "PART_PageDownButton");
                    page.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(bar.Value > 0, "Native track paging works in " + bar.Orientation);
                    bar.Value = 0;
                    var thumb = bar.GetVisualDescendants().OfType<Thumb>().Single();

                    var delta = bar.Orientation == Orientation.Horizontal
                        ? new Vector(12, 0)
                        : new Vector(0, 12);

                    thumb.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragDeltaEvent, Vector = delta });
                    Check(bar.Value > 0, "Native thumb drag still works in " + bar.Orientation);
                }
                standalone.Offset = default;
                var presenter = standalone.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First();
                var pointer = new Pointer(79, PointerType.Mouse, true);
                var point = presenter.TranslatePoint(new Point(4, 4), window)!.Value;
                presenter.RaiseEvent(new PointerWheelEventArgs(presenter, pointer, window, point, 0,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None, new Vector(0, -1)));
                Check(standalone.Offset.Y > 0, "Native wheel input still scrolls the viewport");
                combo.IsDropDownOpen = true;
                Program.Pump(Task.Delay(100));
                var popup = combo.GetVisualDescendants().OfType<Popup>().Single();
                Audit(popup.Child!, "ComboBox dropdown");
                combo.IsDropDownOpen = false;
                prompt.Text = "One line";
                Program.Pump(Task.Delay(100));
                Check(prompt.GetVisualDescendants().OfType<ScrollBar>().All(bar => bar.IsVisible == false), "Prompt scrollbar disappears when overflow is removed");
            }
            finally
            {
                combo.IsDropDownOpen = false;
                window.Close();
                workspace.GetType().Assembly.GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { "Default" });
            }
        }

        private static void Audit(Control root, string context)
        {
            var bars = root.GetVisualDescendants().OfType<ScrollBar>().Where(bar => bar.IsVisible).ToArray();
            Check(bars.Length > 0, context + " contains visible scrollbars");
            foreach (var bar in bars)
            {
                foreach (var state in new[] { "normal", "hover", "pressed" })
                {
                    var pseudo = (IPseudoClasses)bar.Classes;
                    pseudo.Set(":pointerover", state is "hover" or "pressed");
                    pseudo.Set(":pressed", state == "pressed");
                    root.UpdateLayout();

                    var thickness = bar.Orientation == Orientation.Horizontal
                        ? bar.Bounds.Height
                        : bar.Bounds.Width;

                    Check(thickness == 6 && bar.AllowAutoHide == false, context + " " + bar.Orientation + "/" + state + " stays six DIPs without overlay growth");
                    Check(bar.GetVisualDescendants().OfType<Thumb>().Single().GetVisualDescendants().OfType<Border>().Single().CornerRadius == new CornerRadius(3),
                        "Native scrollbar reuses the rounded low-profile thumb");
                    pseudo.Set(":pointerover", false);
                    pseudo.Set(":pressed", false);
                }
            }
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
