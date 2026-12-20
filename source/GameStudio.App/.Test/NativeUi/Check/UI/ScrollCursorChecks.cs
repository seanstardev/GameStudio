using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class ScrollCursorChecks
    {
        public static void Run()
        {
            var text = new TextBox { Text = string.Join('\n', Enumerable.Repeat(new string('x', 150), 40)), AcceptsReturn = true };
            var list = new ListBox { ItemsSource = Enumerable.Range(0, 80).Select(index => "Resource " + index + new string('x', 100)).ToArray() };
            var scroll = new ScrollViewer { Content = new Border { Width = 1000, Height = 1000 } };
            var source = (Control)Program.Create("SourceContextView");
            var combo = new ComboBox { ItemsSource = Enumerable.Range(0, 80).Select(index => "Theme " + index).ToArray(), MaxDropDownHeight = 150 };
            var rail = (Control)Program.Create("ThinScrollView", new Border { Width = 2000, Height = 50 });
            var controls = new Control[] { text, list, scroll, source, combo, rail };
            var grid = new Grid { RowDefinitions = new RowDefinitions("*,*,*,Auto,Auto,Auto"), Cursor = new Cursor(StandardCursorType.Hand) };
            for (var index = 0; index < controls.Length; index++)
            {
                Grid.SetRow(controls[index], index);
                grid.Children.Add(controls[index]);
                ScrollViewer.SetHorizontalScrollBarVisibility(controls[index], ScrollBarVisibility.Auto);
                ScrollViewer.SetVerticalScrollBarVisibility(controls[index], ScrollBarVisibility.Auto);
            }
            var window = new Window { Content = grid, Width = 600, Height = 700, Position = new PixelPoint(-3000, 20), ShowActivated = false };
            window.Show();

            try
            {
                Program.Pump(Task.Delay(100));
                CheckBars(grid, "TextBox, ListBox, ScrollViewer and custom horizontal rail");
                Check(combo.Cursor?.ToString() == "Hand", "Theme/dropdown headers use a hand cursor");
                combo.IsDropDownOpen = true;
                Program.Pump(Task.Delay(80));
                var comboPopup = combo.GetVisualDescendants().OfType<Popup>().Single();
                CheckBars(comboPopup.Child!, "ComboBox popup");
                combo.IsDropDownOpen = false;

                var type = source.GetType().Assembly.GetType("GameStudio.App.SourceResourceDto")!;
                var resources = Array.CreateInstance(type, 60);
                for (var index = 0; index < resources.Length; index++)
                    resources.SetValue(Program.Create("SourceResourceDto", "uid_" + index, "source/document-" + index + ".js", 1000, 30), index);
                source.GetType().GetMethod("ShowResources")!.Invoke(source, new object[] { resources });
                Program.Pump(Task.Delay(100));
                var dropdown = Program.Field(source, "_open");
                var popup = (Popup)Program.Field(dropdown, "_popup");
                CheckBars(popup.Child!, "Source dropdown popup");
                dropdown.GetType().GetMethod("CloseMenu")!.Invoke(dropdown, null);
            }
            finally
            {
                window.Close();
            }
        }

        private static void CheckBars(Control root, string label)
        {
            var bars = root.GetVisualDescendants().OfType<ScrollBar>().Where(bar => bar.IsVisible).ToArray();
            Check(bars.Length > 0, label + " creates real scrollbar templates");
            foreach (var bar in bars)
            {
                bar.Value = bar.Maximum / 2;
                foreach (var state in new[] { "normal", "hover", "pressed" })
                {
                    foreach (var part in bar.GetVisualDescendants().OfType<InputElement>().Prepend(bar))
                    {
                        if (part is Control control)
                        {
                            ((IPseudoClasses)control.Classes).Set(":pointerover", state != "normal");
                            ((IPseudoClasses)control.Classes).Set(":pressed", state == "pressed");
                        }
                    }
                    Program.Pump(Task.Delay(20));
                    foreach (var part in bar.GetVisualDescendants().OfType<InputElement>().Prepend(bar))
                    {
                        if (EffectiveCursor(part) != "Arrow")
                            throw new InvalidOperationException(
                                label + " " + state + " " + part.GetType().Name + " must use Arrow, received " + EffectiveCursor(part));
                    }
                }
            }
            Console.WriteLine("PASS " + label + ": every scrollbar, track, thumb, button and nested template uses Arrow in normal/hover/pressed states.");
        }

        private static string? EffectiveCursor(InputElement element)
        {
            for (Visual? current = element; current != null; current = current.GetVisualParent())
            {
                if (current is InputElement input && input.Cursor != null)
                    return input.Cursor.ToString();
            }

            return null;
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
