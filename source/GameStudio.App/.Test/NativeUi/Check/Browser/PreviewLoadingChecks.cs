using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class PreviewLoadingChecks
    {
        public static void Run()
        {
            Program.Pump(RunAsync(), 30);
        }

        private static async Task RunAsync()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "preview-loading-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(root);
            Directory.CreateDirectory(root);
            var bundle = await PreviewTransportChecks.FixtureAsync(new ResourceLibraryStore(Path.Combine(root, "Workspace")));
            var previewContent = Program.Create("ResourcePreviewContent", bundle);
            await using var contentLifetime = (IAsyncDisposable)previewContent;
            var address = (Uri)previewContent.GetType().GetMethod("Preview")!.Invoke(previewContent, new object[] { 3 })!;
            var browser = (Control)Program.Create("BrowserView", "preview-loading-" + Guid.NewGuid().ToString("N"));
            browser.GetType().GetMethod("ConfigureResourcePreview")!.Invoke(browser, new[] { previewContent });
            var popup = (Popup)Program.Create("ResourcePreviewProgressView");
            var area = new Grid();
            area.Children.Add(browser);
            area.Children.Add(popup);
            var window = new Window { Width = 800, Height = 600, Position = new PixelPoint(-3000, 30), ShowActivated = true, Content = area };
            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            Action<bool> changed = loading =>
            {
                if (loading)
                    popup.GetType().GetMethod("Show")!.Invoke(popup, new object[] { area });
                else
                {
                    popup.GetType().GetMethod("Hide")!.Invoke(popup, null);
                    finished.TrySetResult();
                }
            };

            browser.GetType().GetEvent("PreviewLoadingChangedEvt")!.AddEventHandler(browser, changed);
            window.Show();
            window.Activate();

            try
            {
                await (Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!;
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;

                core.WebResourceRequested += async (_, args) =>
                {
                    if (args.Request.Uri.Contains("/preview/", StringComparison.Ordinal) == false)
                        return;
                    var deferral = args.GetDeferral();

                    try { await Task.Delay(650); }
                    finally { deferral.Dispose(); }
                };

                await (Task)popup.GetType().GetMethod("ShowAsync")!.Invoke(popup, new object[] { area })!;
                browser.GetType().GetMethod("Navigate")!.Invoke(browser, new object[] { address });

                await Task.Delay(100);
                Check(popup.IsOpen, "Resource preview displays a loading popup while the actual browser navigation is pending");
                var content = (Border)popup.Child!;
                var popupRoot = TopLevel.GetTopLevel(content)!;
                Check(popupRoot.TransparencyLevelHint.Contains(WindowTransparencyLevel.Transparent)
                    && popupRoot.Background is ISolidColorBrush transparent && transparent.Color.A == 0,
                    "Resource loader requests transparent native corners when the platform supports them");
                var theme = browser.GetType().Assembly.GetType("GameStudio.App.StudioTheme")!;
                var background = (Color)theme.GetProperty("Background")!.GetValue(null)!;
                Check(popupRoot.TransparencyBackgroundFallback is ISolidColorBrush fallback && fallback.Color == background,
                    "Unsupported popup transparency falls back to the current dark theme background rather than white");
                theme.GetMethod("Select")!.Invoke(null, new object[] { "Forest" });
                background = (Color)theme.GetProperty("Background")!.GetValue(null)!;
                Check(popupRoot.TransparencyBackgroundFallback is ISolidColorBrush themed && themed.Color == background,
                    "The existing popup fallback follows live theme changes");
                theme.GetMethod("Select")!.Invoke(null, new object[] { "Default" });
                var bar = content.GetVisualDescendants().OfType<ProgressBar>().Single();
                Check(bar.IsIndeterminate, "Preview progress does not invent a download percentage");
                var spinner = content.GetVisualDescendants().OfType<Control>().Single(control => control.GetType().Name == "OverlaySpinnerView");
                var handler = Program.Field(spinner, "_handler");
                var rotation = (double)Program.Field(handler, "_rotation");

                await Task.Delay(150);
                Check((double)Program.Field(handler, "_rotation") != rotation, "Preview spinner renders and rotates while the browser loads");

                await finished.Task;
                Check(popup.IsOpen == false, "Completed navigation removes preview progress");
                finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                browser.GetType().GetMethod("Navigate")!.Invoke(browser, new object[] { (Uri)previewContent.GetType().GetMethod("Preview")!.Invoke(previewContent, new object[] { 4 })! });
                Check(popup.IsOpen, "Switching resource files restarts preview loading feedback");

                await finished.Task;
                Check(popup.IsOpen == false, "The replacement preview clears its own loading feedback");
            }
            finally
            {
                popup.GetType().GetMethod("Hide")!.Invoke(popup, null);
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                window.Close();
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
