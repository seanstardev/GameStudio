using System;
using System.IO;
using System.Linq;
using System.Reflection;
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
    internal static class DisabledStateChecks
    {
        public static void Run()
        {
            var enabled = new Button { Content = "Save & close", Background = new SolidColorBrush(Color.Parse("#245A3D")) };
            var icons = Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioIcons")!;
            var label = icons.GetMethod("Label")!.Invoke(null, new[] { "Save & close", icons.GetField("Save")!.GetRawConstantValue(), 14d, 6d });
            var disabled = new Button { Content = label, IsEnabled = false, Background = enabled.Background };
            var toggle = new ToggleButton { Content = "Screenshot on", IsChecked = true, IsEnabled = false };
            var text = new TextBox { Text = "Project title", IsEnabled = false };
            var inheritedButton = new Button { Content = "Waiting for operation" };
            var disabledParent = new StackPanel { IsEnabled = false };
            disabledParent.Children.Add(inheritedButton);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*,*"), ColumnSpacing = 14, RowSpacing = 14, Margin = new Thickness(20) };
            AddRow("Buttons", enabled, disabled);
            AddRow("Selected toggle", new ToggleButton { Content = "Screenshot on", IsChecked = true }, toggle);
            AddRow("Text input", new TextBox { Text = "Project title" }, text);
            AddRow("Dropdown", new ComboBox { ItemsSource = new[] { "Current agent" }, SelectedIndex = 0 }, new ComboBox { ItemsSource = new[] { "Current agent" }, SelectedIndex = 0, IsEnabled = false });
            AddRow("Checkbox", new CheckBox { Content = "Include snap", IsChecked = true }, new CheckBox { Content = "Include snap", IsChecked = true, IsEnabled = false });
            AddRow("Radio option", new RadioButton { Content = "Editor", IsChecked = true }, new RadioButton { Content = "Editor", IsChecked = true, IsEnabled = false });
            AddRow("Toggle switch", new ToggleSwitch { IsChecked = true }, new ToggleSwitch { IsChecked = true, IsEnabled = false });
            AddRow("Parent disabled", new Button { Content = "Waiting for operation" }, disabledParent);
            var window = new Window { Content = grid, Width = 740, Height = 420, Background = new SolidColorBrush(Color.Parse("#0B121D")), Position = new PixelPoint(-3000, 30), ShowActivated = false };
            window.Show();

            try
            {
                Program.Pump(Task.Delay(100));
                Check(PaintedButton(disabled) == Color.Parse("#101E2D"), "Disabled buttons paint the shared blue background rather than the local action colour or Fluent gray");
                Check(PaintedButton(toggle) == Color.Parse("#183544") && toggle.IsChecked == true,
                    "Disabled selected toggles retain a distinct blue selected state");
                Check(disabled.GetVisualDescendants().OfType<Viewbox>().Single().Opacity == 0.58 && disabled.Opacity == 1,
                    "Disabled icons dim once without cascading opacity over the whole control tree");
                Check(text.GetVisualDescendants().OfType<Border>().Any(border => Colour(border.Background) == Color.Parse("#101E2D")),
                    "Disabled text inputs use the shared blue fill");
                Check(inheritedButton.IsEnabled && PaintedButton(inheritedButton) == Color.Parse("#101E2D")
                    && disabledParent.Opacity == 1 && inheritedButton.Opacity == 1,
                    "Inherited disabled states use the same palette without repeatedly fading parent and child");
                using var image = new RenderTargetBitmap(new PixelSize(740, 420));
                image.Render(grid);
                image.Save(Path.Combine(AppContext.BaseDirectory, "disabled-controls.png"));
                disabled.IsEnabled = true;
                Program.Pump(Task.Delay(50));
                Check(PaintedButton(disabled) == Color.Parse("#245A3D") && disabled.GetVisualDescendants().OfType<Viewbox>().Single().Opacity == 1,
                    "Re-enabling restores the action colour and icon without changing control state");
                Console.WriteLine("PASS Shared disabled control palette, checked state, icon treatment and enabled restoration.");
            }
            finally
            {
                window.Close();
            }

            void AddRow(string label, Control active, Control inactive)
            {
                var row = grid.RowDefinitions.Count;
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var title = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.LightSteelBlue };
                Grid.SetRow(title, row);
                Grid.SetRow(active, row);
                Grid.SetRow(inactive, row);
                Grid.SetColumn(active, 1);
                Grid.SetColumn(inactive, 2);
                grid.Children.Add(title);
                grid.Children.Add(active);
                grid.Children.Add(inactive);
            }
        }

        private static Color? PaintedButton(Control button)
            => Colour(button.GetVisualDescendants().OfType<ContentPresenter>().First(presenter => presenter.Name == "PART_ContentPresenter").Background);

        private static Color? Colour(IBrush? brush)
            => (brush as ISolidColorBrush)?.Color;

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
