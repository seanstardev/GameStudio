using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class StartupGameSurfaceChecks
    {
        internal static void Run(bool realGames = false, bool retainedProfile = false,
            string[]? projectNames = null, int observeSeconds = 0)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "startup-surface-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var template = File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"));
            var workspace = new GameStudio.Engine.ProjectWorkspace(Path.Combine(root, "Workspace"));

            var names = projectNames
                ?? (realGames
                ? new[]
                {
                    "Castle Town",
                    "Willowmere",
                    "Sector Zero",
                    "Metroidvania"
                }
                : new[]
                {
                    "First",
                    "Second",
                    "Third",
                    "Fourth"
                });

            foreach (var name in names)
            {
                var game = realGames
                    ? File.ReadAllBytes(Path.Combine(FixtureFolders.Checkout, "source", "GameStudio.Content", "Workspace", "games", name, "game.html"))
                    : template;

                Program.Pump(workspace.CreateAsync(name, game));
            }

            if (retainedProfile)
            {
                var original = Path.Combine(FixtureFolders.Checkout, "source", "GameStudio.Content", "Workspace");
                CopyDirectory(Path.Combine(original, "browser-data", "Studio"), Path.Combine(root, "Workspace", "browser-data", "Studio"));
                File.Copy(Path.Combine(original, "settings.xml"), Path.Combine(root, "Workspace", "settings.xml"), true);
            }

            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));

            var selected = projectNames == null
                ? names[1]
                : names[0];

            settings.GetType().GetMethod("SaveOpenGames")!.Invoke(settings, new object[] { root, names, selected });
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));

            var agent = Program.Create("AgentDefinitionDto", "fixture", "Offline", "favicon", "https://offline.invalid/",
                "Private offline fixture", realGames == false, "", Array.Empty<string>());

            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            catalog.GetType().GetMethod("Save")!.Invoke(catalog, new[] { Program.Create("AgentCatalogDto", agents, Array.Empty<string>()) });
            var window = (Window)Program.Create("MainWindowView");
            Program.Set(window, "_settings", settings);
            Program.Set(window, "_agentCatalog", catalog);
            window.Width = 1500;
            window.Height = 930;
            window.Position = new PixelPoint(-3000, 30);
            window.ShowActivated = false;

            try
            {
                window.Show();
                Program.Pump((Task)Program.Field(window, "_startupTask"), 90);
                var active = Program.Field(window, "_activeProject");
                var browser = (Control)active.GetType().GetProperty("Browser")!.GetValue(active)!;
                var deadline = Stopwatch.StartNew();
                while ((string)Program.Field(browser, "_gameStartupPhase") != "ready" && deadline.Elapsed < TimeSpan.FromSeconds(45))
                    Program.Pump(Task.Delay(50));

                Console.WriteLine("Startup report: " + window.GetType().GetProperty("StartupReport")!.GetValue(window));
                foreach (var project in ((IList)Program.Field(window, "_projects")).Cast<object>())
                    Dump(project, ReferenceEquals(project, active));

                CheckSurface(active, "restored active game");
                window.Width = 1100;
                window.Height = 700;
                Program.Pump(Task.Delay(150));
                CheckSurface(active, "resized active game");
                if (observeSeconds > 0)
                {
                    Program.Pump(Task.Delay(TimeSpan.FromSeconds(observeSeconds)));
                    foreach (var project in ((IList)Program.Field(window, "_projects")).Cast<object>())
                        Dump(project, ReferenceEquals(project, active));

                    var controller = (CoreWebView2Controller)Program.Field(browser, "_controller");
                    using var image = new MemoryStream();
                    var capture = Stopwatch.StartNew();
                    Program.Pump(controller.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image), 15);
                    File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "startup-game-probe.png"), image.ToArray());
                    Console.WriteLine("PASS active game captured after observation; capture=" + capture.ElapsedMilliseconds + " ms.");
                }
            }
            finally
            {
                window.Close();
                Program.Pump(Task.Delay(150));
                FixtureFolders.Delete(root);
            }
        }

        private static void Dump(object project, bool active)
        {
            var browser = (Control)project.GetType().GetProperty("Browser")!.GetValue(project)!;
            var handle = (IntPtr)Program.Field(browser, "_window");
            var holder = GetParent(handle);
            GetClientRect(handle, out var native);
            GetClientRect(holder, out var parent);
            var controller = (CoreWebView2Controller?)Program.Field(browser, "_controller");

            var state = new
            {
                Name = project.GetType().GetProperty("Name")!.GetValue(project), active,
                BrowserBounds = browser.Bounds.ToString(), Native = native, Holder = parent,
                NativeHandle = handle.ToInt64(), HolderHandle = holder.ToInt64(),
                NativeVisible = IsWindowVisible(handle), ControllerVisible = controller?.IsVisible,
                ControllerBounds = controller?.Bounds.ToString(),
                ControllerParent = controller?.ParentWindow.ToInt64(),
                Phase = Program.Field(browser, "_gameStartupPhase"),
                Occlusion = Program.Field(browser, "_rightOcclusion"),
                ChildCentreIncluded = IncludesCentre(handle), HolderCentreIncluded = IncludesCentre(holder)
            };

            Console.WriteLine(JsonSerializer.Serialize(state, new JsonSerializerOptions { IncludeFields = true }));
        }

        private static void CheckSurface(object project, string caption)
        {
            var browser = (Control)project.GetType().GetProperty("Browser")!.GetValue(project)!;
            var phase = (string)Program.Field(browser, "_gameStartupPhase");
            if (phase != "ready")
            {
                Dump(project, true);

                throw new InvalidOperationException(
                    "Game did not reach ready: " + caption + "; phase=" + phase);
            }

            var handle = (IntPtr)Program.Field(browser, "_window");
            var controller = (CoreWebView2Controller)Program.Field(browser, "_controller");
            GetClientRect(handle, out var native);
            var window = TopLevel.GetTopLevel(browser)!;
            var origin = browser.TranslatePoint(new Point(browser.Bounds.Width / 2, browser.Bounds.Height / 2), window)!.Value;

            var hit = ChildWindowFromPointEx(window.TryGetPlatformHandle()!.Handle,
                new NativePointDto { X = (int)(origin.X * window.RenderScaling), Y = (int)(origin.Y * window.RenderScaling) }, 1);

            Console.WriteLine("Native centre hit=" + hit + "; expected holder=" + GetParent(handle));

            if (IsWindowVisible(handle) == false
                || controller.IsVisible == false || native.Right < 100 || native.Bottom < 100
                || controller.Bounds.Width != native.Right || controller.Bounds.Height != native.Bottom
                || IncludesCentre(handle) == false || IncludesCentre(GetParent(handle)) == false || hit != GetParent(handle))
            {
                Dump(project, true);

                throw new InvalidOperationException(
                    "A ready game is not visible through its complete native viewport: " + caption);
            }

            Console.WriteLine("PASS " + caption + " is ready, visible, correctly sized and unclipped at its centre.");
        }

        private static void CopyDirectory(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var entry in Directory.EnumerateFileSystemEntries(source))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    continue;

                var destination = Path.Combine(target, Path.GetFileName(entry));
                if ((attributes & FileAttributes.Directory) != 0)
                    CopyDirectory(entry, destination);
                else
                    File.Copy(entry, destination);
            }
        }

        private static bool IncludesCentre(IntPtr window)
        {
            GetClientRect(window, out var bounds);
            var region = CreateRectRgn(0, 0, 0, 0);

            try
            {
                return GetWindowRgn(window, region) == 0 || PtInRegion(region, bounds.Right / 2, bounds.Bottom / 2);
            }
            finally
            {
                DeleteObject(region);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRectDto
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePointDto
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr ChildWindowFromPointEx(IntPtr window, NativePointDto point, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetParent(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetClientRect(IntPtr window, out NativeRectDto rect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int GetWindowRgn(IntPtr window, IntPtr region);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

        [DllImport("gdi32.dll", EntryPoint = "PtInRegion")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PtInRegion(IntPtr region, int x, int y);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr value);
    }
}
