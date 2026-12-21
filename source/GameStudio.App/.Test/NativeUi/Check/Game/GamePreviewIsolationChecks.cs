using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class GamePreviewIsolationChecks
    {
        internal static void Run(bool warningsOnly = false)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "preview-isolation-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var sector = FixtureFolders.StartupGame(root, stall: true);
            var original = File.ReadAllBytes(sector);
            var workspace = new GameStudio.Engine.ProjectWorkspace(Path.Combine(root, "Workspace"));
            var template = File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"));
            Program.Pump(workspace.CreateAsync("Healthy", template));
            Program.Pump(workspace.CreateAsync("Other", template));
            Program.Pump(workspace.CreateAsync("Sector", original));
            // Creation assigns a new identity. Preserve both independent baselines.
            var copy = Path.Combine(root, "Workspace", "games", "Sector", "game.html");
            var created = File.ReadAllBytes(copy);
            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            Call(settings, "SaveOpenGames", root, new[] { "Healthy", "Other", "Sector" }, "Healthy");
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));

            var agent = Program.Create("AgentDefinitionDto", "fixture", "Offline", "favicon",
                "https://offline.invalid/", "Private fixture", !warningsOnly, "", Array.Empty<string>());

            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            Call(catalog, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            var main = (Window)Program.Create("MainWindowView");
            Program.Set(main, "_settings", settings);
            Program.Set(main, "_agentCatalog", catalog);
            main.Position = new PixelPoint(-3000, 30);
            main.ShowActivated = false;
            Task? hung = null;

            try
            {
                main.Show();
                Program.Pump((Task)Program.Field(main, "_startupTask"), 60);
                var projects = ((IList)Program.Field(main, "_projects")).Cast<object>().ToArray();
                var healthy = projects.Single(item => (string)Property(item, "Name") == "Healthy");
                var other = projects.Single(item => (string)Property(item, "Name") == "Other");
                var broken = projects.Single(item => (string)Property(item, "Name") == "Sector");
                var browser = Property(healthy, "Browser");
                var otherBrowser = Property(other, "Browser");
                var brokenBrowser = Property(broken, "Browser");
                browser.GetType().GetEvent("FailedEvt")!.AddEventHandler(browser, new Action<string>(message => Console.WriteLine("Preview failure: " + message)));
                browser.GetType().GetEvent("DiagnosticErrorEvt")!.AddEventHandler(browser, new Action<Exception>(error => Console.WriteLine("Preview diagnostic: " + error)));
                Until(() => Ready(browser), "The selected restored game starts normally");
                Check(Field(otherBrowser, "_controller") == null && Field(brokenBrowser, "_controller") == null
                    && Field(otherBrowser, "_previewProcess") == null && Field(brokenBrowser, "_previewProcess") == null,
                    "Restored hidden games have no controller or browser process");

                if (warningsOnly)
                {
                    Until(() => Field(main, "_ai") != null, "Offline agent selected");
                    var page = Program.Field(main, "_ai");
                    var notice = (Control)Program.Field(main, "_notice");
                    var message = (TextBlock)Program.Field(notice, "_message");
                    var monitor = Field(browser, "_previewMonitor")!;
                    Until(() => Field(page, "_controller") != null, "Offline agent has a controller");
                    Call(page, "RecordAgentStall");
                    Call(page, "RecordAgentStall");
                    Check(!notice.IsVisible, "Repeated agent reports alone stay silent");
                    Call(monitor, "ReportUnresponsive");
                    Check(notice.IsVisible && message.Text!.Contains("Offline"), "A concurrent native report identifies the active agent");
                    Until(() => !notice.IsVisible, "Healthy preview clears its own notice", 6);
                    Call(page, "SetAgentPageActive", false);
                    Call(page, "RecordAgentStall");
                    Call(page, "SetAgentPageActive", true);
                    Call(monitor, "ReportUnresponsive");
                    Check(notice.IsVisible && message.Text!.Contains("Healthy") && !message.Text.Contains("Offline"),
                        "Inactive and stale reports do not implicate an agent");
                    Call(notice, "Show", "Unrelated alert");
                    Until(() => !(bool)Field(browser, "_previewUnresponsive")!, "Preview recovers", 6);
                    Check(notice.IsVisible && message.Text == "Unrelated alert", "Recovery preserves unrelated alerts");
                    return;
                }

                var core = Core(browser);
                // Only the explicitly supplied game contains the hazardous shader.
                // The public fixture stalls on a promise before any gameplay code runs.
                if (FixtureFolders.SampleWorkspace != null)
                {
                    var renderer = core.ExecuteScriptAsync("(()=>{const gl=document.createElement('canvas').getContext('webgl');if(!gl)return null;const e=gl.getExtension('WEBGL_debug_renderer_info');return gl.getParameter(e?e.UNMASKED_RENDERER_WEBGL:gl.RENDERER);})()");
                    Program.Pump(renderer);
                    Console.WriteLine("Fixture renderer=" + renderer.Result);
                    Check((renderer.Result == "null" || renderer.Result.Contains("SwiftShader", StringComparison.OrdinalIgnoreCase))
                        && (Environment.GetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS")?.Contains("--use-angle=swiftshader", StringComparison.Ordinal) == true),
                        "The known-bad shader fixture has software-only or unavailable WebGL, never the live app's GPU");
                }

                var healthyPid = checked((int)core.BrowserProcessId);
                Call(Field(browser, "_previewMonitor")!, "ReportUnresponsive");
                Until(() => (bool)Field(browser, "_previewUnresponsive")! == false,
                    "A native unresponsive report clears when the trusted wrapper responds again", 6);

                Program.Pump(core.ExecuteScriptAsync("window.retainedPreviewToken='keep'; true"));
                Activate(other);
                Until(() => Ready(otherBrowser), "First selection starts the second game");
                var otherCore = Core(otherBrowser);
                var otherPid = checked((int)otherCore.BrowserProcessId);
                Check(healthyPid != otherPid, "Games have distinct WebView2 browser process groups");
                var firstGpu = core.Environment.GetProcessInfos().Where(item => item.Kind == CoreWebView2ProcessKind.Gpu).Select(item => item.ProcessId).ToArray();
                var secondGpu = otherCore.Environment.GetProcessInfos().Where(item => item.Kind == CoreWebView2ProcessKind.Gpu).Select(item => item.ProcessId).ToArray();
                Check(firstGpu.Length > 0 && secondGpu.Length > 0 && firstGpu.Intersect(secondGpu).Any() == false,
                    "Game browser groups have distinct GPU helper processes");
                Activate(healthy);
                Check(ReferenceEquals(core, Core(browser)), "Ordinary switching retains the exact controller");
                var retained = core.ExecuteScriptAsync("window.retainedPreviewToken");
                Program.Pump(retained);
                Check(retained.Result == "\"keep\"", "Ordinary switching preserves the live document");

                Activate(broken);
                Program.Pump((Task)Property(brokenBrowser, "WhenInitialized"), 30);
                var sectorPid = checked((int)Core(brokenBrowser).BrowserProcessId);
                Check(sectorPid != healthyPid && sectorPid != otherPid, "The tested preview has its own browser process group");
                Program.Pump(Task.Delay(2500));
                Activate(other);
                var clock = Stopwatch.StartNew();
                var responsive = otherCore.ExecuteScriptAsync("2+2");
                Program.Pump(responsive, 5);
                Check(responsive.Result == "4", "A healthy renderer responds while the unchanged test game starts");
                Console.WriteLine("Healthy response during Sector startup=" + clock.ElapsedMilliseconds + " ms");
                Activate(broken);
                Program.Pump((Task)Call(main, "HandleNativeGameActionAsync", "stop-preview", Property(broken, "Id"))!, 10);
                Check((bool)Property(brokenBrowser, "PreviewStopped") && Exited(sectorPid), "Native Stop terminates only the test game's owned browser group");
                Check(Directory.Exists((string)Field(brokenBrowser, "_profilePath")!) == false,
                    "An exited private game browser cache is reclaimed before Retry can reuse its path");
                Check(Exited(healthyPid) == false && Exited(otherPid) == false, "Stopping the test game leaves both healthy browser groups alive");
                var export = (byte[])Call(Property(broken, "Files"), "CaptureExport", null!, "aider")!;
                Check(export.Length > 0, "Stopped game source remains available for agent repair");
                Program.Pump((Task)Call(main, "HandleNativeGameActionAsync", "retry-preview", Property(broken, "Id"))!, 10);
                Program.Pump((Task)Property(brokenBrowser, "WhenInitialized"), 30);
                Check(checked((int)Core(brokenBrowser).BrowserProcessId) != sectorPid, "Explicit Retry creates a fresh private browser group");
                Program.Pump((Task)Call(brokenBrowser, "StopPreviewAsync")!, 10);

                Activate(healthy);
                hung = ObserveAsync(core.ExecuteScriptAsync("for(;;){}"));
                Until(() => (bool)Field(browser, "_previewUnresponsive")!, "A blocked renderer is detected without game-specific code", 20);
                Check(((Task)Call(browser, "CaptureOptionalScreenshotAsync")!).IsCompleted,
                    "An unresponsive preview cannot hold optional screenshot posting");
                Program.Set(browser, "_nativeEnginePending", 1);
                Program.Set(main, "_handoffBusy", true);
                Call(main, "UpdatePostControls");
                var gameTabs = Program.Field(main, "_gameTabs");
                var recoveryViews = (IDictionary)Field(gameTabs, "_recoveries")!;
                var recovery = recoveryViews[(string)Property(healthy, "Id")]!;
                Check(((Control)Property(recovery, "Action")).IsEnabled,
                    "Native Stop remains enabled while a posting operation is waiting on the preview");
                var stopping = (Task)Call(gameTabs, "RequestAsync", "stop-preview", Property(healthy, "Id"))!;
                Program.Pump(Task.Delay(300));
                Check(stopping.IsCompleted == false && Exited(healthyPid) == false,
                    "Stop waits for the admitted native operation before terminating the renderer");
                Program.Set(browser, "_nativeEnginePending", 0);
                Program.Pump(stopping, 10);
                Program.Set(main, "_handoffBusy", false);
                Call(main, "UpdatePostControls");
                Check(Exited(healthyPid) && Exited(otherPid) == false, "A hung renderer stops without terminating another game's browser");
                Program.Pump((Task)Call(browser, "RetryPreviewAsync")!, 10);
                Until(() => Ready(browser), "Retry loads current project source after terminating a hung renderer");
                Check(ReferenceEquals(core, Core(browser)) == false, "Retry replaces the failed controller explicitly");
                var previewPath = Path.Combine(root, "Workspace", "games", "Healthy", "snap.png");

                var previewBefore = File.Exists(previewPath)
                    ? File.ReadAllBytes(previewPath)
                    : null;

                var slowRenderer = ObserveAsync(Core(browser).ExecuteScriptAsync("const end=Date.now()+7000;while(Date.now()<end){};true"));
                var optionalClock = Stopwatch.StartNew();
                var optional = (Task)Call(browser, "CaptureOptionalScreenshotAsync")!;
                Program.Pump(optional, 7);
                Check(Property(optional, "Result") == null && optionalClock.ElapsedMilliseconds >= 4500
                    && optionalClock.ElapsedMilliseconds < 6500,
                    "A newly stalled ready preview releases optional screenshot posting after its five-second budget");
                Program.Pump(slowRenderer, 10);
                Program.Pump((Task)Field(browser, "_pendingCapture")!, 10);
                Check(previewBefore == null
                    ? File.Exists(previewPath) == false
                    : File.ReadAllBytes(previewPath).SequenceEqual(previewBefore),
                    "A late screenshot result never overwrites snap.png");

                _ = ObserveAsync(Core(browser).CallDevToolsProtocolMethodAsync("Page.crash", "{}"));
                Until(() => Field(browser, "_controller") == null && (bool)Property(browser, "PreviewStopped"),
                    "An actual main-renderer crash retires its controller and invalidates stale page authority", 15);
                var otherReply = otherCore.ExecuteScriptAsync("6*7");
                Program.Pump(otherReply, 5);
                Check(otherReply.Result == "42", "A renderer crash leaves another game responsive");
                Program.Pump((Task)Call(browser, "RetryPreviewAsync")!, 10);
                Until(() => Ready(browser), "Explicit Retry recovers after an actual main-renderer crash");

                var tabs = (Control)Program.Field(main, "_gameTabs");
                tabs.Measure(tabs.Bounds.Size);
                using (var image = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(tabs.Bounds.Width), (int)Math.Ceiling(tabs.Bounds.Height))))
                {
                    image.Render(tabs);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "game-preview-tabs.png"));
                }
                Check(File.ReadAllBytes(sector).SequenceEqual(original)
                    && File.ReadAllBytes(copy).SequenceEqual(created),
                    "Source and copied preview game bytes are unchanged");
                var gpu = Core(browser).Environment.GetProcessInfos().Where(item => item.Kind == CoreWebView2ProcessKind.Gpu).Select(item => item.ProcessId);
                Console.WriteLine("Healthy private GPU process IDs=" + string.Join(",", gpu));

                void Activate(object project)
                {
                    Program.Pump((Task)Call(main, "ActivateGameAsync", project)!, 5);
                }
            }
            catch (Exception)
            {
                foreach (var project in ((IList)Program.Field(main, "_projects")).Cast<object>())
                {
                    var preview = Property(project, "Browser");
                    Console.WriteLine("Failure state: " + Property(project, "Name") + "; phase=" + Field(preview, "_gameStartupPhase")
                        + "; init=" + Property(preview, "InitializationReport") + "; inactive=" + Field(preview, "_projectInactive")
                        + "; profile=" + Field(preview, "_profilePath") + "; source=" + Field(preview, "_pendingUrl"));
                }
                foreach (var log in Directory.EnumerateFiles(Path.Combine(root, "Workspace", "logs"), "*", SearchOption.AllDirectories))
                    Console.WriteLine(File.ReadAllText(log));

                throw;
            }
            finally
            {
                Program.Set(main, "_handoffBusy", false);
                main.Close();
                Program.Pump((Task)Call(main, "CloseProjectAsync")!, 30);
                FixtureFolders.Delete(root);
            }
        }

        private static async Task ObserveAsync(Task task)
        {
            try
            {
                await task;
            }
            catch (Exception)
            {
                // Explicit termination may fail an outstanding renderer command.
            }
        }

        private static bool Exited(int pid)
        {
            try
            {
                using var process = Process.GetProcessById(pid);

                return process.HasExited;
            }
            catch (ArgumentException)
            {
                return true;
            }
        }

        private static bool Ready(object browser)
            => (string)Field(browser, "_gameStartupPhase")! == "ready";

        private static CoreWebView2 Core(object browser)
            => ((CoreWebView2Controller)Field(browser, "_controller")!).CoreWebView2;

        private static object? Field(object owner, string name)
            => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner);

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object? Call(object owner, string name, params object[] arguments)
            => owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(owner, arguments);

        private static void Until(Func<bool> ready, string message, int seconds = 30)
        {
            var clock = Stopwatch.StartNew();
            while (ready() == false && clock.Elapsed < TimeSpan.FromSeconds(seconds))
                Program.Pump(Task.Delay(50));

            Check(ready(), message);
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(
                    message);

            Console.WriteLine("PASS " + message);
        }
    }
}
