using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class AppFullscreenChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "app-fullscreen-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            File.WriteAllText(Path.Combine(root, "Workspace", "agents.xml"), "<GameStudioAgents version=\"1\"><tags/><agents/></GameStudioAgents>");
            var main = (Window)Program.Create("MainWindowView");
            main.ShowActivated = false;
            main.Position = new PixelPoint(-2800, 40);
            main.Show();

            try
            {
                Program.Pump((Task)Program.Field(main, "_startupTask"));
                var button = (Button)Program.Field(main, "_applicationFullscreenButton");
                var toolbar = (Control)Program.Field(main, "_toolbarFrame");
                var body = (Control)Program.Field(main, "_browsers");
                var originalState = main.WindowState;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(100));

                Check(main.WindowState == WindowState.FullScreen && toolbar.IsVisible && body.IsVisible,
                    "App fullscreen retains the complete Studio workspace and toolbar");
                Check((bool)Program.Field(main, "_applicationFullscreen") && button.Width == 32 && button.Height == 32
                    && button.CornerRadius == new CornerRadius(16),
                    "The app fullscreen button shares the existing 32px circular style");
                var hint = (Avalonia.Controls.Primitives.Popup)Program.Field(main, "_applicationFullscreenHint");

                Check(hint.IsOpen && ((Border)hint.Child!).Child is TextBlock { Text: "Press Esc to exit fullscreen" },
                    "App fullscreen displays its temporary Escape hint");
                main.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                Program.Pump(Task.Delay(100));

                Check(main.WindowState == originalState && (bool)Program.Field(main, "_applicationFullscreen") == false && hint.IsOpen == false,
                    "Escape restores the original window state and dismisses the hint");
                main.WindowState = WindowState.Maximized;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                Check(main.WindowState == WindowState.Maximized, "Button toggle restores a previously maximized window");
                main.WindowState = originalState;
                var prompts = (Control)Program.Create("PromptHistoryView", new TextBox(), Program.Create("PromptLibraryModel"));

                var icons = new[] { "_open", "_savedOpen", "_phraseOpen" }
                    .Select(field => (Button)Program.Field(prompts, field)).ToArray();

                Check(icons.All(item => item.Content is Grid { Children.Count: 3 }
                    && ((Grid)item.Content).Children.OfType<Viewbox>().Count() == 2),
                    "Recent, Saved and Phrase book captions each retain their chevron and add one compact SVG");

                var iconWindow = new Window
                {
                    Width = 680, Height = 90, ShowActivated = false, Position = new PixelPoint(-2800, 40),
                    Content = prompts, Background = new SolidColorBrush(Color.Parse("#0B121D"))
                };

                iconWindow.Show();
                Program.Pump(Task.Delay(100));
                using (var image = new RenderTargetBitmap(new PixelSize(680, 90)))
                {
                    image.Render(prompts);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "prompt-icons.png"));
                }
                iconWindow.Close();
            }
            finally
            {
                main.Close();
                Program.Pump((Task)main.GetType().GetMethod("CloseProjectAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(main, null)!);
                FixtureFolders.Delete(root);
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
