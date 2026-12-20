using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class WebViewLifetimeChecks
    {
        internal static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "webview-lifetime-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var browser = (Control)Program.Create("BrowserView", "failed");
            var other = (Control)Program.Create("BrowserView", "unaffected");

            var window = new Window
            {
                Width = 640, Height = 480, ShowActivated = false,
                Position = new PixelPoint(-3000, 20), Content = browser
            };

            var second = new Window
            {
                Width = 320, Height = 240, ShowActivated = false,
                Position = new PixelPoint(-3000, 520), Content = other
            };

            var failures = new List<string>();
            var diagnostics = new List<Exception>();
            browser.GetType().GetEvent("FailedEvt")!.AddEventHandler(browser, (Action<string>)failures.Add);
            browser.GetType().GetEvent("DiagnosticErrorEvt")!.AddEventHandler(browser, (Action<Exception>)diagnostics.Add);
            window.Show();
            second.Show();

            try
            {
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 45);
                Program.Pump((Task)other.GetType().GetProperty("WhenInitialized")!.GetValue(other)!, 45);
                var controller = Controller(browser);
                CheckAgentStartup(browser, controller);
                controller.Close();
                browser.IsVisible = false;
                browser.IsVisible = true;
                ChangePresentation(browser, window);
                Check(Program.Field(browser, "_controller") == null && failures.Count == 1,
                    "A controller closed before ProcessFailed is retired on visibility update, once.");
                Check(diagnostics.Count == 1 && diagnostics[0] is InvalidOperationException,
                    "The original native controller failure is retained as diagnostic evidence.");
                CheckUnrelatedErrors(browser);
                Recover(browser);

                Controller(browser).Close();
                Call(browser, "ResizeBrowser");
                Check(Program.Field(browser, "_controller") == null && failures.Count == 2,
                    "Native resize retires a disposed controller without escaping its callback.");
                Recover(browser);

                Controller(browser).Close();
                Call(browser, "OnThemeChanged");
                Check(Program.Field(browser, "_controller") == null && failures.Count == 3,
                    "Theme changes retire a disposed controller without a synchronous exception.");
                Recover(browser);
                controller = Controller(browser);
                var processId = checked((int)controller.CoreWebView2.BrowserProcessId);
                var otherController = Controller(other);
                Check(processId != otherController.CoreWebView2.BrowserProcessId && FixtureProcessJob.Contains(processId),
                    "Only this fixture's isolated browser process can be terminated.");

                using (var process = Process.GetProcessById(processId))
                    process.Kill();

                WaitUntil(() => Program.Field(browser, "_controller") == null);
                ChangePresentation(browser, window);
                Check(failures.Count == 4 && diagnostics.Count == 4,
                    "Actual browser-process exit invalidates the controller before later UI changes.");
                Check(ReferenceEquals(otherController, Controller(other)),
                    "An unrelated browser controller is preserved.");
                Program.Pump(otherController.CoreWebView2.ExecuteScriptAsync("21 * 2"));
                Recover(browser);
                Check(failures.Count == 4, "Explicit reload recovers without a repeated failure banner.");

                Controller(browser).Close();
                Call(browser, "CloseBrowser");
                Call(browser, "CloseBrowser");
                browser.IsVisible = false;
                Check(Program.Field(browser, "_controller") == null,
                    "Close is idempotent after native disposal and later visibility changes.");
            }
            finally
            {
                Call(browser, "CloseBrowser");
                Call(other, "CloseBrowser");
                window.Close();
                second.Close();
                FixtureFolders.Delete(root);
            }
        }

        private static void ChangePresentation(Control browser, Window window)
        {
            for (var index = 0; index < 4; index++)
            {
                browser.IsVisible = index % 2 == 0;
                Call(browser, "SetAgentPageActive", index % 2 == 0);
                Call(browser, "SetMuted", index % 2 == 0);
                window.Width += 10;
                window.Height += 10;
                browser.GetType().GetMethod("OnThemeChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(browser, null);
                Program.Pump(Task.Delay(30));
            }
        }

        private static void CheckAgentStartup(Control browser, CoreWebView2Controller controller)
        {
            var method = browser.GetType().GetMethod("StartAgentControllerAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
            var attempts = 0;
            var reports = new List<Exception>();
            var current = true;
            var disconnected = new COMException("Disconnected", unchecked((int)0x80010108));

            Task<CoreWebView2Controller?> Start(Func<Task<CoreWebView2Controller?>> create)
                => (Task<CoreWebView2Controller?>)method.Invoke(null,
                    new object[] { create, (Func<bool>)(() => current), (Action<Exception>)reports.Add })!;

            var retry = Start(() => ++attempts == 1
                ? Task.FromException<CoreWebView2Controller?>(disconnected)
                : Task.FromResult<CoreWebView2Controller?>(controller));

            Program.Pump(retry);

            Check(attempts == 2 && retry.Result == controller && reports.Count == 1 && reports[0] == disconnected,
                "Agent startup retries a disconnected creation and keeps its diagnostic.");

            foreach (var error in new[] { disconnected, new COMException("Other", unchecked((int)0x80004005)) })
            {
                reports.Clear();
                attempts = 0;
                var failed = Start(() => { attempts++; throw error; });

                try { Program.Pump(failed); }
                catch (COMException original) when (ReferenceEquals(original, error)) { }

                Check(failed.IsFaulted && attempts == (error == disconnected
                    ? 3
                    : 1) && reports.Count == attempts - 1,
                    "Persistent disconnects stop after two retries and unrelated errors fail immediately.");
            }

            attempts = 0;
            var stale = Start(() => { attempts++; throw disconnected; });
            current = false;
            Program.Pump(stale);
            Check(stale.Result == null && attempts == 1, "Closing the agent during backoff prevents another attempt.");
        }

        private static void CheckUnrelatedErrors(Control browser)
        {
            var method = browser.GetType().GetMethod("IsClosedController", BindingFlags.Static | BindingFlags.NonPublic)!;
            foreach (var error in new Exception[]
            {
                new InvalidOperationException("Unrelated programming failure."),
                new COMException("Unrelated native failure.", unchecked((int)0x80004005))
            })
            {
                Check((bool)method.Invoke(null, new object[] { error })! == false,
                    "Unrelated errors are not classified as disposed-controller outcomes.");
            }
        }

        private static void Recover(Control browser)
        {
            Call(browser, "Reload");
            WaitUntil(() => Program.Field(browser, "_controller") != null);
            Program.Pump(Task.Delay(200));
            var evaluation = Controller(browser).CoreWebView2.ExecuteScriptAsync("21 * 2");
            Program.Pump(evaluation);
            Check(evaluation.Result == "42", "A replacement controller executes script successfully.");
        }

        private static CoreWebView2Controller Controller(Control browser)
            => (CoreWebView2Controller)Program.Field(browser, "_controller");

        private static void Call(Control browser, string name, params object[] arguments)
            => browser.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(browser, arguments);

        private static void WaitUntil(Func<bool> condition)
        {
            var clock = Stopwatch.StartNew();
            while (condition() == false && clock.Elapsed < TimeSpan.FromSeconds(45))
                Program.Pump(Task.Delay(50));

            Check(condition(), "Controller lifecycle completed within the fixture deadline.");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
