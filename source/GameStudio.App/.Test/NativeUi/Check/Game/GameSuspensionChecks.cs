using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class GameSuspensionChecks
    {
        public static void Run()
        {
            var browser = (Control)Program.Create("BrowserView", "SuspensionFixture-" + Guid.NewGuid().ToString("N"));
            var failures = new List<string>();
            var deferred = new List<string>();
            browser.GetType().GetEvent("FailedEvt")!.AddEventHandler(browser, (Action<string>)failures.Add);
            browser.GetType().GetEvent("SuspensionDeferredEvt")!.AddEventHandler(browser, (Action<string>)deferred.Add);
            var window = new Window { Width = 600, Height = 400, Content = browser, Position = new PixelPoint(-2900, 30), ShowActivated = false };
            window.Show();

            try
            {
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 30);

                var controller = Program.Field(browser, "_controller") as CoreWebView2Controller
                    ?? throw new InvalidOperationException(
                        "The private suspension browser did not initialize.");

                var core = controller.CoreWebView2;
                Require((bool)Program.Field(browser, "_navigationComplete") == false,
                    "A new controller does not count as a completed game navigation");
                Active(false);
                Require(controller.IsVisible == false && core.IsMuted && core.IsSuspended == false && failures.Count == 0,
                    "Startup defers suspension while hiding and muting the not-yet-loaded game");
                Active(true);
                core.AddWebResourceRequestedFilter("https://suspension.invalid/*", CoreWebView2WebResourceContext.All);

                core.WebResourceRequested += (_, args) =>
                {
                    const string html = "<!doctype html><title>Private suspension fixture</title><p>Local game</p><script>window.frameCount=0;function frame(){window.frameCount++;requestAnimationFrame(frame)}frame();</script>";
                    args.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), 200, "OK", "Content-Type: text/html; charset=utf-8");
                };

                var sawLoading = false;
                core.NavigationStarting += (_, _) => sawLoading = (bool)Program.Field(browser, "_navigationComplete") == false;
                browser.GetType().GetMethod("Navigate")!.Invoke(browser, new object[] { new Uri("https://suspension.invalid/game") });
                for (var attempt = 0; attempt < 200 && (bool)Program.Field(browser, "_navigationComplete") == false; attempt++)
                    Program.Pump(Task.Delay(25));

                Require(sawLoading && (bool)Program.Field(browser, "_navigationComplete"),
                    "Native navigation events mark loading and completion before suspension admission");
                Active(false);
                Require(controller.IsVisible == false && core.IsMuted && failures.Count == 0,
                    "An actual inactive WebView2 is hidden and muted without treating a declined suspend as an error");
                Console.WriteLine("Native suspension accepted: " + core.IsSuspended);
                Active(true);
                Require(controller.IsVisible && core.IsSuspended == false,
                    "Activating a game resumes its browser and restores visibility");

                // Exercise the documented false outcome deterministically against the current native controller.
                Program.Set(browser, "_projectInactive", true);
                browser.IsVisible = false;
                core.IsMuted = true;
                deferred.Clear();
                Result(false);
                Result(false);
                Require(deferred.Count == 1 && failures.Count == 0,
                    "Repeated best-effort declines produce one diagnostic instead of an error banner");
                Program.Set(browser, "_awakeOperations", 1);
                Result(false);
                Require(deferred.Count == 1, "A save or validation awake scope excludes stale suspension results");
                Program.Set(browser, "_awakeOperations", 0);
                Program.Set(browser, "_navigationComplete", false);
                Result(false);
                Require(deferred.Count == 1, "Loading a replacement document excludes stale suspension results");
                Program.Set(browser, "_navigationComplete", true);
                Active(true);
                Result(false);
                Require(deferred.Count == 1, "An activation during suspension excludes the previous inactive result");
                Program.Set(browser, "_projectInactive", true);
                browser.IsVisible = false;
                Result(false);
                Require(deferred.Count == 2, "A later inactive episode can record its own deferred diagnostic");
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                Result(false);
                Require(deferred.Count == 2 && failures.Count == 0,
                    "A retired controller cannot publish a late suspension diagnostic");
                Console.WriteLine("PASS Startup navigation admission, native suspension/resume, best-effort reporting, deduplication and stale-state guards.");

                void Active(bool active)
                    => Program.Pump((Task)browser.GetType().GetMethod("SetProjectActiveAsync")!.Invoke(browser, new object[] { active })!);

                void Result(bool suspended)
                    => browser.GetType().GetMethod("ReportSuspensionResult", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(browser, new object[] { controller, suspended });
            }
            finally
            {
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                window.Close();
            }
        }

        private static void Require(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
