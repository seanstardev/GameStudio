using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class RecoveryChecks
    {
        public static void Window(string mode)
        {
            var runtime = Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioRuntime")!;
            Program.Pump((Task)runtime.GetMethod("InitializeAsync")!.Invoke(null, null)!, 90);
            if (mode == "--recovery-blocked")
            {
                var folders = (GameStudio.Content.StudioFoldersDto)runtime.GetProperty("Folders")!.GetValue(null)!;
                var settings = Program.Create("AppSettings", folders.Workspace);
                settings.GetType().GetMethod("SaveOpenGames")!.Invoke(settings, new object[] { folders.Root, new[] { "Meadow", "Summit" }, "Meadow" });
            }

            var window = (Window)Program.Create("MainWindowView");
            window.Width = 1360;
            window.Height = 900;
            window.Position = new PixelPoint(-3500, 30);
            window.ShowActivated = false;
            window.Show();

            try
            {
                Program.Pump((Task)Program.Field(window, "_startupTask"), 120);
                Check(((Control)Program.Field(window, "_loading")).IsVisible == false, "Startup releases the screen before landing or recovery");
                var tabs = (System.Collections.IList)Program.Field(window, "_projects");
                if (mode == "--new-user")
                {
                    var folders = (GameStudio.Content.StudioFoldersDto)runtime.GetProperty("Folders")!.GetValue(null)!;
                    var expected = Path.Combine(AppContext.BaseDirectory, "StudioTests", "NewUser", "Content");
                    Check(folders.Root == expected && !File.Exists(Path.Combine(expected, "previous-run")), "New user starts clean at the same path");
                    Check(tabs.Count == 0 && ((Control)Program.Field(window, "_landing")).IsVisible, "First launch shows the landing screen");
                    Check(!((Button)Program.Field(window, "_choose")).IsEnabled, "Test session cannot switch to personal content");
                    File.WriteAllText(Path.Combine(expected, "previous-run"), "reset witness");

                    return;
                }
                if (mode == "--recovery-resume")
                {
                    var recovery = Program.Field(window, "_recovery");
                    int FindingCount()
                        => (int)recovery.GetType().GetProperty("Count")!.GetValue(recovery)!;

                    for (var i = 0; i < 1500 && FindingCount() != 4; i++)
                        Program.Pump(Task.Delay(20));

                    Check(tabs.Count == 2 && FindingCount() == 4 && window.OwnedWindows.Count == 0, "Deferred games rediscovered quietly on restart");
                    var menu = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "StudioMenu");
                    var flyout = (Flyout)menu.Flyout!;
                    flyout.ShowAt(menu);
                    Program.Pump(Task.Delay(250));

                    var recover = ((StackPanel)flyout.Content!).Children.OfType<Button>()
                        .Single(b => AutomationProperties.GetAutomationId(b) == "StudioMenuRecovery");

                    Check(recover.IsEnabled, "Recovery menu enabled");
                    recover.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Click("Review-Harbour");
                    Click("UseDisk");
                    Click("Confirm");
                    Click("Continue");
                    Check(tabs.Count == 2 && FindingCount() == 3, "Adoption clears just its row and leaves an unopened game closed");

                    return;
                }
                if (mode == "--recovery-blocked")
                {
                    Click("Continue");
                    var landing = (Control)Program.Field(window, "_landing");
                    for (var i = 0; i < 500 && landing.IsVisible == false; i++)
                        Program.Pump(Task.Delay(20));
                    Check(tabs.Count == 0 && landing.IsVisible, "All blocked returns to landing");
                    Program.Pump((Task)Program.Field(window, "_scanTask"), 90);
                    for (var i = 0; i < 200 && window.OwnedWindows.Count > 0; i++)
                        Program.Pump(Task.Delay(20));
                    Button? missing = null;
                    for (var i = 0; i < 1000 && missing == null; i++)
                    {
                        Program.Pump(Task.Delay(20));

                        missing = landing.GetVisualDescendants().OfType<Button>()
                            .FirstOrDefault(item => AutomationProperties.GetAutomationId(item) == "OpenGameItem-Meadow");
                    }

                    Check(missing != null, "Missing game remains selectable");
                    missing!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Click("Restore");
                    Click("Back");
                    Click("Later");
                    Click("Continue");
                    Check(tabs.Count == 0, "Direct review deferral does not open the game");

                    return;
                }

                Check(tabs.Count == 1, "Only the healthy tab opened");
                Click("Review-Harbour");
                Click("UseDisk");
                Click("Back");
                Click("Later");
                Click("Review-Orchard");
                Click("Restore");
                Click("Confirm");
                Click("Continue");
                Check(tabs.Count == 2, "Only the resolved returning game resumed");
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.OfType<Window>().ToArray())
                    owned.Close();
                window.Close();
                for (var i = 0; i < 600 && (bool)Program.Field(window, "_closeReady") == false; i++)
                    Program.Pump(Task.Delay(20));
            }

            void Click(string id)
            {
                for (var i = 0; i < 500; i++)
                {
                    Program.Pump(Task.Delay(20));

                    var button = window.OwnedWindows.OfType<Window>().SelectMany(dialog => dialog.GetVisualDescendants())
                        .OfType<Button>().FirstOrDefault(item => item.IsEffectivelyEnabled && AutomationProperties.GetAutomationId(item) == "Recovery" + id);

                    if (button == null)
                        continue;

                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Console.WriteLine("Clicked " + id);

                    return;
                }
                throw new InvalidOperationException("Missing recovery button " + id);
            }
        }

        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "recovery-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);

            try
            {
                var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
                settings.GetType().GetMethod("EnsureCreated")!.Invoke(settings, null);
                var seed = Assembly.Load("GameStudio.App").GetType("GameStudio.App.RecoveryScenario")!.GetMethod("SeedAsync")!;
                Program.Pump(Task.Run(() => (Task)seed.Invoke(null, new[] { root, settings })!), 120);
                Program.Pump(Task.Run(() => VerifyAsync(root)), 150);
            }
            finally
            {
                FixtureFolders.Delete(root);
            }
        }

        private static async Task VerifyAsync(string root)
        {
            var games = Path.Combine(root, "Workspace", "games");
            foreach (var (name, kind) in new[]
            {
                ("Lantern", GameRecoveryKindEnum.Healthy), ("Harbour", GameRecoveryKindEnum.Changed),
                ("Orchard", GameRecoveryKindEnum.Invalid), ("Summit", GameRecoveryKindEnum.Different),
                ("Meadow", GameRecoveryKindEnum.Missing), ("Lighthouse", GameRecoveryKindEnum.Changed)
            })
            {
                var folder = Path.Combine(games, name);
                var file = Path.Combine(folder, "game.html");
                var store = new CheckpointStore(folder);
                var scan = await store.InspectGameAsync(false);
                Check(scan.Kind == kind && scan.CanRestore == false, name + " scan " + scan.Kind);
                if (kind == GameRecoveryKindEnum.Healthy)
                    continue;

                if (name == "Orchard")
                {
                    using var held = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
                    var locked = await store.InspectGameAsync(true);
                    Check(locked.Kind == GameRecoveryKindEnum.Unavailable && locked.CanRestore == false, "Locked file blocks writes");
                }
                var review = await store.InspectGameAsync(true);
                Check(review.Kind == kind && review.CanRestore && review.CanAdopt == (kind == GameRecoveryKindEnum.Changed), name + " review " + review.Kind);
                var backup = Path.Combine(root, name + ".html");
                review.Export(backup, true);
                var local = File.ReadAllBytes(backup);

                var disk = review.CanCopy
                    ? File.ReadAllBytes(file)
                    : null;

                if (disk != null)
                {
                    var copy = backup + ".copy";
                    review.Export(copy, false);
                    Check(File.ReadAllBytes(copy).SequenceEqual(disk), "Exact disk export");

                    try
                    {
                        review.Export(copy, true);
                        throw new InvalidOperationException("Overwrote an existing file");
                    }
                    catch (IOException)
                    {
                        Check(File.ReadAllBytes(copy).SequenceEqual(disk), "Failed export preserves the copy");
                    }
                    File.AppendAllText(file, "external");

                    try
                    {
                        await store.ResolveGameAsync(review, review.CanAdopt);
                        throw new InvalidOperationException("Stale review accepted");
                    }
                    catch (IOException)
                    {
                        Check(File.ReadAllText(file).EndsWith("external", StringComparison.Ordinal), "Concurrent modification retained");
                    }
                    File.WriteAllBytes(file, disk);
                }
                var adopt = name == "Harbour";
                if (adopt)
                    await InterruptedAsync(folder, store, review);
                else
                    await store.ResolveGameAsync(review, false);
                Check(File.ReadAllBytes(file).SequenceEqual(adopt
                    ? disk!
                    : local), name + " exact resolution");
                using var session = await ProjectSession.OpenAsync(new FileProjectStorage(folder));
                var rows = await session.ReadOpeningHistoryAsync(ContentIdentity.Hash(File.ReadAllBytes(file)), default);
                Check(rows.Count == (adopt
                    ? 0
                    : name == "Lighthouse"
                        ? 2
                        : 1), name + " reopened with expected History");
                if (name == "Lighthouse")
                {
                    await session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { rows[0].Name });

                    await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows[0].Name });
                    Check(File.ReadAllBytes(file).SequenceEqual(local), "Restore preserves exact Redo and Undo");
                }
            }
        }

        private static async Task InterruptedAsync(string folder, CheckpointStore store, GameRecoveryDto review)
        {
            var original = Path.Combine(folder, "state", "base.html");
            var saved = File.ReadAllBytes(original);
            File.AppendAllText(original, "changed");

            try
            {
                await store.ResolveGameAsync(review, true);
                throw new InvalidOperationException("Stale History accepted");
            }
            catch (IOException)
            {
                Check(File.ReadAllBytes(original).Length > saved.Length, "History divergence blocks adoption");
            }
            File.WriteAllBytes(original, saved);
            var files = new[] { "snap.png", "checkpoint/one/witness", "resource/art", "user/private.json" };
            foreach (var file in files)
            {
                var path = Path.Combine(folder, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "preserve");
            }

            Action<string> interrupt = path =>
            {
                if (path == "state/base.html")
                    throw new IOException("Simulated interruption");
            };

            var interrupted = (CheckpointStore)Activator.CreateInstance(typeof(CheckpointStore),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { folder, interrupt }, null)!;

            try
            {
                await interrupted.ResolveGameAsync(review, true);
                throw new InvalidOperationException("Fault did not fire");
            }
            catch (IOException error) when (error.Message == "Simulated interruption")
            {
                new CheckpointStore(folder).Recover();
            }

            Check(files.All(file => File.ReadAllText(Path.Combine(folder, file)) == "preserve"),
                "Interrupted adoption resumes without touching checkpoint, resource, save or preview");
        }

        private static void Check(bool ok, string message)
        {
            if (ok == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
