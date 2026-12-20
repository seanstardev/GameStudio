using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace GameStudio.App.NativeUiTests
{
    internal static class DropdownHeadingChecks
    {
        public static void Run()
        {
            var source = Program.Create("SourceContextView");
            var resources = Program.Create("ResourcePickerView");
            var prompts = Program.Create("PromptHistoryView", new TextBox());

            var openers = new object[]
            {
                Program.Field(source, "_open"),
                Program.Field(resources, "_open"),
                Program.Field(prompts, "_open"),
                Program.Field(prompts, "_savedOpen"),
                Program.Field(prompts, "_phraseOpen"),
                Program.Field(Program.Create("SnapshotPickerView"), "_open")
            };

            var titles = new[] { "Source", "Resources", "Recent prompts", "Saved prompts", "Phrase book", "Snapshots" };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*"), ColumnSpacing = 12, Margin = new Thickness(12) };
            var headings = new StackPanel[titles.Length];
            for (var index = 0; index < openers.Length; index++)
            {
                var popup = (Popup)Program.Field(openers[index], "_popup");
                var body = (Border)popup.Child!;
                popup.Child = null;
                var heading = (StackPanel)((StackPanel)body.Child!).Children[0];
                headings[index] = heading;
                var titleRow = (Grid)heading.Children[0];
                var icon = (Viewbox)titleRow.Children[0];
                var title = (TextBlock)titleRow.Children[1];
                var rule = (Border)heading.Children[1];
                if (title.Text != titles[index] || title.FontSize != 15 || title.FontWeight != FontWeight.SemiBold
                    || heading.Spacing != 8 || rule.Height != 1 || icon.Width != 16
                    || titleRow.ColumnSpacing != 8 || Grid.GetColumn(title) != 1)
                    throw new InvalidOperationException(
                        "Dropdown heading treatment differs: " + titles[index]);

                Grid.SetColumn(body, index);
                body.VerticalAlignment = VerticalAlignment.Top;
                grid.Children.Add(body);
                Console.WriteLine("PASS Shared title, typography, spacing and divider: " + titles[index]);
            }

            var resourceLabel = ((Panel)((Button)openers[1]).Content!).Children.OfType<TextBlock>().Single();
            if (resourceLabel.Text != "Resources")
                throw new InvalidOperationException(
                    "The upload-area Resources caption must be plural.");

            var window = new Window { FontFamily = new FontFamily("Segoe UI"), Content = grid, Width = 1900, Height = 650, ShowActivated = false, Position = new PixelPoint(-3000, 30), Background = new SolidColorBrush(Color.Parse("#0B121D")) };
            window.Show();

            try
            {
                Program.Pump(System.Threading.Tasks.Task.Delay(100));
                using var image = new RenderTargetBitmap(new PixelSize(1900, 650));
                image.Render(window);
                image.Save(Path.Combine(AppContext.BaseDirectory, "dropdown-headings.png"));
                var failures = 0;
                for (var index = 0; index < headings.Length; index++)
                    failures += ComposedAlignmentChecks.Audit(headings[index], "dropdown-heading-" + index);
                if (failures != 0)
                    throw new InvalidOperationException("Dropdown title alignment failures: " + failures);
                Console.WriteLine("PASS Plural Resources button; measured all six actual dropdown headings.");
            }
            finally
            {
                window.Close();
            }
        }
    }
}
