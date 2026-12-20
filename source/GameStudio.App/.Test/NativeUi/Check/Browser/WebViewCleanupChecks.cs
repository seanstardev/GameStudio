using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class WebViewCleanupChecks
    {
        internal static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "webview-cleanup-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            foreach (var mode in new[] { "return", "throw", "terminate" })
            {
                var folder = Path.Combine(root, mode);
                Directory.CreateDirectory(folder);

                var launch = new ProcessStartInfo(Environment.ProcessPath
                    ?? throw new InvalidOperationException(
                        "The native fixture executable is unavailable."))
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };

                launch.ArgumentList.Add("--webview-cleanup-child");
                launch.ArgumentList.Add(mode);
                launch.ArgumentList.Add(folder);

                using var child = Process.Start(launch)
                    ?? throw new InvalidOperationException(
                        "The private cleanup child did not start.");

                var output = child.StandardOutput.ReadToEndAsync();
                var errors = child.StandardError.ReadToEndAsync();

                try
                {
                    Program.Pump(child.WaitForExitAsync(), 45);
                    Program.Pump(Task.WhenAll(output, errors));
                    var witness = Path.Combine(folder, "processes.txt");
                    if (File.Exists(witness) == false)
                        throw new InvalidOperationException(
                            "Cleanup child failed before observing WebViews: " + output.Result + errors.Result);

                    var ids = File.ReadAllLines(witness).Select(int.Parse).ToArray();
                    var deadline = Stopwatch.StartNew();
                    while (ids.Any(Alive) && deadline.Elapsed < TimeSpan.FromSeconds(5))
                        Program.Pump(Task.Delay(50));
                    if (ids.Length < 2 || ids.Any(Alive))
                        throw new InvalidOperationException(
                            "WebView processes survived the " + mode + " fixture: " + string.Join(",", ids.Where(Alive)));
                    if (mode == "return" && child.ExitCode != 0 || mode == "throw" && child.ExitCode != 1
                        || mode == "terminate" && child.ExitCode == 0)
                        throw new InvalidOperationException(
                            "Cleanup changed the expected fixture outcome: " + mode + " / " + child.ExitCode + errors.Result);
                    Console.WriteLine("PASS " + mode + ": all " + ids.Length + " owned WebView processes exited; parent harness remains alive.");
                }
                finally
                {
                    if (child.HasExited == false)
                    {
                        child.Kill();
                        child.WaitForExit(5000);
                    }
                }
            }

            FixtureFolders.Delete(root);
        }

        internal static void Child(string mode, string root)
        {
            var full = Path.GetFullPath(root);
            if (full.StartsWith(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == false)
                throw new InvalidOperationException(
                    "Cleanup fixture profiles must remain inside private test output.");
            FixtureFolders.Use(full);
            var browser = (Control)Program.Create("BrowserView", "cleanup-" + Guid.NewGuid().ToString("N"));
            var window = new Window { Width = 640, Height = 480, Position = new PixelPoint(-3000, 30), ShowActivated = false, Content = browser };
            window.Show();
            Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 30);
            var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
            core.NavigateToString("<!doctype html><title>Private cleanup fixture</title><p>Cleanup verification</p>");
            Program.Pump(Task.Delay(300));
            var ids = core.Environment.GetProcessInfos().Select(info => info.ProcessId).Distinct().ToArray();
            if (ids.Length < 2 || ids.All(FixtureProcessJob.Contains) == false)
                throw new InvalidOperationException(
                    "The actual WebView processes are not all contained by this fixture's cleanup job.");
            File.WriteAllLines(Path.Combine(full, "processes.txt"), ids.Select(id => id.ToString()));
            Console.WriteLine("Observed owned WebViews: " + string.Join(",", ids));
            Console.Out.Flush();

            // Deliberately bypass browser/window disposal to exercise the exit safety net.
            if (mode == "throw")
                throw new InvalidOperationException(
                    "Intentional fixture failure before WebView teardown.");
            if (mode == "terminate")
            {
                using var self = Process.GetCurrentProcess();
                self.Kill();
            }
        }

        private static bool Alive(int processId)
        {
            try
            {
                using var process = Process.GetProcessById(processId);

                return process.HasExited == false;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
