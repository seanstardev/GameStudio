using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace GameStudio.App.NativeUiTests
{
    internal static class ToolbarNoticeChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "toolbar-notice-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var main = (Window)Program.Create("MainWindowView");
            var layout = (Control)main.Content!;
            main.Content = null;
            var browsers = (Grid)Program.Field(main, "_browsers");
            browsers.Children.Add(new Border { Background = new SolidColorBrush(Color.Parse("#142638")) });

            var window = new Window
            {
                Content = layout, Width = 1280, Height = 700, Position = new PixelPoint(-3000, 30),
                ShowActivated = false, Background = new SolidColorBrush(Color.Parse("#0B121D")),
                Foreground = new SolidColorBrush(Color.Parse("#DCE7F7")), FontSize = 13
            };

            var notice = (Control)Program.Field(main, "_notice");
            var toolbar = (Control)Program.Field(main, "_toolbarFrame");
            var show = notice.GetType().GetMethod("Show")!;
            var clear = notice.GetType().GetMethod("Clear")!;
            window.Show();

            try
            {
                Program.Pump(Task.Delay(100));
                var original = browsers.Bounds;
                var toolbarBounds = toolbar.Bounds;
                const string warning = "An update may reload this game. Unsaved edits may be lost; saving may conflict with the update.";
                show.Invoke(notice, new object[] { warning });
                Check(notice.IsVisible && notice.Opacity == 0,
                    "The warning begins its entrance animation over the existing toolbar");
                Program.Pump(Task.Delay(250));
                Check(browsers.Bounds == original && toolbar.Bounds == toolbarBounds,
                    "Showing the warning changes neither the toolbar nor the main panel bounds");
                Check(notice.Bounds.Width == toolbar.Bounds.Width && notice.Bounds.Height <= toolbar.Bounds.Height
                    && notice.TranslatePoint(default, layout) is { Y: 0 },
                    "The warning covers only the top toolbar strip");
                Check(notice.Opacity == 1 && ((TranslateTransform)notice.RenderTransform!).Y == 0
                    && ((Avalonia.Threading.DispatcherTimer)Program.Field(notice, "_animation")).IsEnabled == false,
                    "The slide/fade reaches its final state and stops its animation timer");

                using (var image = new RenderTargetBitmap(new PixelSize(1280, 700)))
                {
                    image.Render(layout);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "toolbar-warning.png"));
                }

                ((Button)((Grid)((Border)notice).Child!).Children.Last()).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(30));
                Check(notice.IsVisible == false && browsers.Bounds == original,
                    "Dismissal reveals the original toolbar without shifting the application");

                show.Invoke(notice, new object[] { new string('W', 2000) });
                Program.Pump(Task.Delay(250));
                Check(browsers.Bounds == original && toolbar.Bounds == toolbarBounds,
                    "An unusually long warning cannot increase toolbar height");
                var message = (TextBlock)Program.Field(notice, "_message");
                Check(message.TextTrimming == TextTrimming.CharacterEllipsis && ToolTip.GetTip(message) is string text && text.Length == 2000,
                    "Long messages retain full hover text while remaining inside the toolbar");
                window.Width = 1600;
                Program.Pump(Task.Delay(50));
                Check(notice.Bounds.Width == toolbar.Bounds.Width,
                    "The warning follows the toolbar width when the window is resized");
                show.Invoke(notice, new object[] { warning });
                clear.Invoke(notice, null);
                Check(((Avalonia.Threading.DispatcherTimer)Program.Field(notice, "_animation")).IsEnabled == false,
                    "Clearing during entrance stops animation immediately");
                show.Invoke(notice, new object[] { warning });
                window.Content = null;
                Check(notice.IsVisible == false
                    && ((Avalonia.Threading.DispatcherTimer)Program.Field(notice, "_animation")).IsEnabled == false,
                    "Detaching the toolbar releases both the warning and its animation");
            }
            finally
            {
                window.Close();
                ((IDisposable)Program.Field(main, "_clipboard")).Dispose();
                ((IDisposable)Program.Field(main, "_applicationCover")).Dispose();
                FixtureFolders.Delete(root);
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
