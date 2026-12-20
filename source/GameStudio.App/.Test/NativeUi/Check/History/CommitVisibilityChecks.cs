using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class CommitVisibilityChecks
    {
        public static void Run(bool delayed = false)
        {
            var repo = FixtureFolders.Checkout;
            var root = Path.Combine(AppContext.BaseDirectory, "native-commit-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(root);
            var game = Path.Combine(root, "Workspace", "games", "Background");
            Directory.CreateDirectory(game);
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Template", "game-template.html"), Path.Combine(game, "game.html"));
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "index.html"), Path.Combine(root, "Data", "index.html"));
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Agent", "agent-reference.txt"), Path.Combine(root, "Data", "Agent", "agent-reference.txt"));
            var original = File.ReadAllBytes(Path.Combine(game, "game.html"));

            var opening = (Task)Assembly.Load("GameStudio.App").GetType("GameStudio.App.NativeProjectEngine")!
                .GetMethod("OpenAsync")!.Invoke(null, new object[] { root, "Background", CancellationToken.None })!;

            Program.Pump(opening);
            var engine = opening.GetType().GetProperty("Result")!.GetValue(opening)!;
            using var files = (IDisposable)Program.Create("ProjectFilesProxy", root, true, "Background", true);
            Call(files, "AttachEngine", engine);
            var content = Program.Create("StudioContent", root);
            var address = (Uri)content.GetType().GetProperty("IndexUri")!.GetValue(content)!;
            var browser = (Control)Program.Create("BrowserView", "native-commit-" + Guid.NewGuid().ToString("N"));
            using var gate = new SemaphoreSlim(1, 1);
            Call(browser, "EnableProjectBridge", files, content, gate);

            var window = new Window
            {
                Width = 1000, Height = 760, Position = new PixelPoint(-3000, 30),
                ShowActivated = false, Content = browser
            };

            using var cover = (IDisposable)Program.Create("ApplicationBusyView", window);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var coverClosed = false;
            Task? applying = null;

            browser.GetType().GetEvent("StorageBusyRequestedEvt")!.AddEventHandler(browser, new Func<bool, bool>(_ => true));
            browser.GetType().GetEvent("ApplicationBusyRequestedEvt")!.AddEventHandler(browser, new Func<bool, Task>(async busy =>
            {
                await (Task)Call(cover, "SetBusyAsync", "fixture", "Background", busy)!;
                if (busy)
                {
                    entered.TrySetResult();
                    await release.Task;
                }
                else
                {
                    coverClosed = true;
                }
            }));

            try
            {
                window.Show();
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 60);
                Call(browser, "Navigate", address);
                var controller = (CoreWebView2Controller)Program.Field(browser, "_controller");
                var core = controller.CoreWebView2;
                Wait(() => Read("!!window.gameStudioShell?.canReload()") == "true");
                Program.Pump((Task)Call(browser, "SetProjectActiveAsync", false)!);

                const string patch = "*** Begin Patch\n*** Add File: agents_docs/background.md\n+Background commit\n*** End Patch";
                var clock = Stopwatch.StartNew();
                applying = (Task)Call(browser, "ApplyDiffAsync", "diff-native-visibility", patch, "Background")!;
                Program.Pump(entered.Task, 30);

                Check(controller.IsVisible && core.IsSuspended == false && core.IsMuted && browser.IsVisible == false,
                    "Native background commit wakes and mutes its controller without selecting the game");
                Check(Read("document.visibilityState") == "\"visible\"",
                    "Background wrapper is foreground-scheduled during commit admission");
                Check(File.ReadAllBytes(Path.Combine(game, "game.html")).AsSpan().SequenceEqual(original),
                    "Commit waits for cover admission before changing authoritative source");

                if (delayed)
                {
                    Program.Pump(Task.Delay(1000));
                    Check(applying.IsCompleted == false && controller.IsVisible,
                        "Delayed admission keeps the same native transaction awake without a visibility rescue");
                }
                release.TrySetResult();
                Program.Pump(applying, 45);
                var session = (ProjectSession)engine.GetType().GetProperty("Session")!.GetValue(engine)!;
                var history = session.ReadHistoryAsync();
                Program.Pump(history);

                Check(history.Result.Count == 1 && history.Result[0].State == HistoryStateEnum.Applied,
                    "Background V4A commit produces one applied native journal");
                Check((int)Program.Field(browser, "_awakeOperations") == 0 && controller.IsVisible == false && coverClosed,
                    "Completed native commit releases its cover and awake lease and restores hidden state");
                Console.WriteLine("PASS Native background commit elapsed " + clock.ElapsedMilliseconds + " ms; delayed=" + delayed);

                string Read(string script)
                {
                    var reading = core.ExecuteScriptAsync(script);
                    Program.Pump(reading);

                    return reading.Result;
                }
            }
            finally
            {
                release.TrySetResult();
                if (applying != null && applying.IsCompleted == false)
                    Program.Pump(applying, 45);
                Call(browser, "CloseBrowser");
                window.Close();
                files.Dispose();
                Program.Pump((Task)files.GetType().GetProperty("EngineCompletion")!.GetValue(files)!);
            }
        }

        private static object? Call(object target, string method, params object[] arguments)
            => target.GetType().GetMethod(method)!.Invoke(target, arguments);

        private static void Wait(Func<bool> predicate)
        {
            var clock = Stopwatch.StartNew();
            while (predicate() == false)
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(30))
                    throw new TimeoutException(
                        "Native commit fixture did not become ready.");
                Program.Pump(Task.Delay(30));
            }
        }

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
