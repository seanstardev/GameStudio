using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using GameStudio.App;

namespace GameStudio.Gallery
{
    /// <summary>Captures local WebView2 content offscreen for the headless dialog renderer.</summary>
    internal static class ResourceFrames
    {
        internal static readonly string[] Files = { "jump.wav", "Level map.json", "Lantern.svg", "Scenery.zip",
            "island.png", "walk.webm", "three.html", "lights.js", "ship.glb" };

        private static string Folder
            => Path.Combine(PreviewCache.Folder("Default"), "Media");

        private static string PathFor(string file)
            => Path.Combine(Folder, file + ".png");

        internal static Bitmap Read(string file)
            => new(PathFor(file));

        internal static async Task PrepareAsync()
        {
            if (Files.All(file => File.Exists(PathFor(file))))
                return;

            using var worker = PreviewCache.StartWorker("--frames");
            await worker.WaitForExitAsync();
            if (worker.ExitCode != 0)
                throw new InvalidOperationException("The local resource preview worker failed. See the Gallery failure log.");
        }

        internal static async Task CaptureAsync()
        {
            await ControlExamples.PrepareAsync();
            Directory.CreateDirectory(Folder);
            foreach (var file in Files)
            {
                if (File.Exists(PathFor(file)))
                    continue;

                await using var content = new ResourcePreviewContent(ResourceExamples.Sample(file));
                var browser = new BrowserView("resource-preview");
                browser.ConfigureResourcePreview(content);
                var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                browser.FailedEvt += message => loaded.TrySetException(new InvalidOperationException(message));

                browser.PreviewLoadingChangedEvt += loading =>
                {
                    if (loading == false)
                        loaded.TrySetResult();
                };

                var owner = new Window
                {
                    Content = browser, Width = 618, Height = 550, ShowActivated = false, ShowInTaskbar = false,
                    Position = new PixelPoint(-4000, 40), SystemDecorations = SystemDecorations.None
                };

                try
                {
                    owner.Show();
                    await browser.WhenInitialized.WaitAsync(TimeSpan.FromSeconds(20));
                    browser.Navigate(content.Preview(0));
                    await loaded.Task.WaitAsync(TimeSpan.FromSeconds(12));

                    await Task.Delay(350);

                    var png = await browser.CaptureScreenshotAsync();
                    var temporary = PathFor(file) + "." + Environment.ProcessId + ".tmp";
                    await File.WriteAllBytesAsync(temporary, png);
                    File.Move(temporary, PathFor(file), true);
                }
                finally
                {
                    browser.CloseBrowser();
                    owner.Close();
                }
            }
        }
    }
}
