using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace GameStudio.App.NativeUiTests
{
    internal static class ActionButtonChecks
    {
        public static void Run()
        {
            var assembly = Assembly.Load("GameStudio.App");
            var style = assembly.GetType("GameStudio.App.ActionButtonStyle")!;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(8) };
            var regular = new Button { Content = "Open game", Height = 32 };
            row.Children.Add(regular);
            foreach (var colour in new[] { "Amber", "Green", "Blue" })
            {
                var button = new Button { Content = colour };
                style.GetMethod(colour)!.Invoke(null, new object[] { button });
                row.Children.Add(button);
            }

            var saveIcon = (string)assembly.GetType("GameStudio.App.StudioIcons")!.GetField("Save")!.GetRawConstantValue()!;
            var confirmation = (Button)Program.Create("ConfirmationButtonView", "Save", saveIcon, 15.0);
            style.GetMethod("Green")!.Invoke(null, new object[] { confirmation });
            row.Children.Add(confirmation);
            var window = new Window { Width = 600, Height = 64, Content = row, ShowActivated = false, Position = new PixelPoint(-3000, 30), Background = new SolidColorBrush(Color.Parse("#0B121D")) };
            window.Show();

            try
            {
                Program.Pump(Task.Delay(80));
                foreach (var button in row.Children.OfType<Button>())
                {
                    if (button.Bounds.Height != regular.Bounds.Height)
                        throw new InvalidOperationException("All coloured actions, including confirmation content, must match regular 32-DIP buttons.");
                }

                using var image = new RenderTargetBitmap(new PixelSize(600, 64));
                image.Render(window);
                image.Save(Path.Combine(AppContext.BaseDirectory, "action-buttons.png"));
                Console.WriteLine("PASS Amber, Green, Blue and confirmation actions match the regular button at 32 DIPs.");
            }
            finally
            {
                window.Close();
            }
        }
    }
}
