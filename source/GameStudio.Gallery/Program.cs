using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using GameStudio.App;
using GameStudio.Content;

namespace GameStudio.Gallery
{
    /// <summary>Selects live inspection, headless rendering or smoke verification and owns the isolated Gallery session.</summary>
    internal static class Program
    {
        internal static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameStudio.Gallery");
        internal static readonly string Root = Path.Combine(Home, "Sessions", Guid.NewGuid().ToString("N"));
        internal static bool Headless { get; private set; }

        [STAThread]
        public static int Main(string[] args)
        {
            Directory.CreateDirectory(Home);

            try
            {
                Headless = args.Length > 0 && args[0] is not ("--checkpoints" or "--cards");
                Directory.CreateDirectory(Path.Combine(Root, "Workspace", "games"));
                StudioRuntime.Use(new ContentStore(Root, ContentPolicyEnum.Authoring));
                var app = AppBuilder.Configure<GalleryApp>();
                if (!Headless)
                    return app.UsePlatformDetect().StartWithClassicDesktopLifetime(args, ShutdownMode.OnMainWindowClose);

                if (args[0] == "--frames")
                    app.UsePlatformDetect().SetupWithoutStarting();
                else
                    app.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
                var run = RunAsync(args);
                using var stop = new System.Threading.CancellationTokenSource();
                run.GetAwaiter().OnCompleted(stop.Cancel);
                Dispatcher.UIThread.MainLoop(stop.Token);
                return run.GetAwaiter().GetResult();
            }
            catch (Exception problem)
            {
                File.WriteAllText(Path.Combine(Home, "failure.log"), problem.ToString());
                return 1;
            }
            finally
            {
                try { Directory.Delete(Root, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static async Task<int> RunAsync(string[] args)
        {
            await Task.Yield();
            if (args[0] == "--frames")
            {
                await ResourceFrames.CaptureAsync();

                return 0;
            }
            if (args[0] == "--smoke")
                return await GallerySmokeChecks.RunAsync();
            if (args[0] != "--render" || args.Length is < 2 or > 3 || !StudioTheme.Names.Contains(args[1]))
                throw new ArgumentException("Expected --render <theme> or --smoke.");
            StudioTheme.Select(args[1]);

            using var stop = args.Length == 3
                ? System.Threading.EventWaitHandle.OpenExisting(args[2])
                : null;

            return await PreviewCache.RenderAsync(args[1], stop);
        }
    }
}
