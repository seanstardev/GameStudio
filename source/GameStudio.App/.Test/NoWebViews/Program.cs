using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace GameStudio.App.NoWebViewsTests
{
    /// <summary>Checks the Studio host with browser creation disabled.</summary>
    internal static class Program
    {
        [STAThread]
        public static void Main()
        {
            AppBuilder.Configure<Application>().UsePlatformDetect().SetupWithoutStarting();
            var type = Assembly.Load("GameStudio.App").GetType("GameStudio.App.BrowserView")!;
            var switches = type.Assembly.GetType("GameStudio.App.DevelopmentSwitches")!;
            if (switches.GetField("DisableWebViewsForTesting")?.GetRawConstantValue() is not true)
                throw new InvalidOperationException(
                    "This isolation fixture requires DevelopmentSwitches.DisableWebViewsForTesting = true.");

            var panel = new StackPanel();

            var window = new Window
            {
                Content = panel,
                Width = 600,
                Height = 400,
                ShowActivated = false,
                Position = new PixelPoint(-3000, 20)
            };

            window.Show();

            try
            {
                foreach (var name in new[] { "Agent", "Studio", "LaterAgent" })
                {
                    var profile = "NoWebViews-" + name + "-" + Guid.NewGuid().ToString("N");
                    var view = (Control)Activator.CreateInstance(type, profile)!;
                    var ready = (Task)type.GetProperty("WhenInitialized")!.GetValue(view)!;
                    if (ready.IsCompletedSuccessfully == false)
                        throw new InvalidOperationException(
                            "Disabled browser initialization must never stall startup.");

                    type.GetMethod("Navigate")!.Invoke(view, new object[] { new Uri("https://example.invalid/") });
                    panel.Children.Add(view);
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var controller = type.GetField("_controller", flags)!.GetValue(view);
                    var nativeWindow = (IntPtr)type.GetField("_window", flags)!.GetValue(view)!;
                    var path = (string)type.GetField("_profilePath", flags)!.GetValue(view)!;
                    if (controller != null || nativeWindow != IntPtr.Zero || Directory.Exists(path))
                        throw new InvalidOperationException(
                            "A disabled view created a WebView controller, custom native host or profile.");

                    panel.Children.Remove(view);
                    type.GetMethod("CloseBrowser")!.Invoke(view, null);
                }

                Console.WriteLine("PASS Enabled isolation mode keeps startup complete and prevents initial/later agent and Studio WebViews, native browser hosts and profiles.");
            }
            finally
            {
                window.Close();
            }
        }
    }
}
