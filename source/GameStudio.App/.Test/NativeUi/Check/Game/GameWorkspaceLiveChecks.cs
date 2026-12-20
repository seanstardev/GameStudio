using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class GameWorkspaceLiveChecks
    {
        public static void Run()
        {
            var repo = FixtureFolders.Checkout;
            var folder = Path.Combine(AppContext.BaseDirectory, "native-workspace-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            var gameFolder = Path.Combine(folder, "Workspace", "games", "Fixture");
            Directory.CreateDirectory(gameFolder);
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "index.html"), Path.Combine(folder, "Data", "index.html"));
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Template", "game-template.html"), Path.Combine(gameFolder, "game.html"));
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Template", "game-template.html"), Path.Combine(folder, "Data", "Template", "game-template.html"));
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Agent", "agent-reference.txt"), Path.Combine(folder, "Data", "Agent", "agent-reference.txt"));
            var settings = Program.Create("AppSettings", Path.Combine(folder, "Workspace"));

            FixtureFolders.Use(folder);
            Call(settings, "SaveOpenGames", folder, new[] { "Fixture" }, "Fixture");
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(folder, "Workspace"));

            var agent = Program.Create("AgentDefinitionDto", "fixture", "Offline", "favicon", "https://workspace.invalid/", "No provider loaded", true, "", Array.Empty<string>());

            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            Call(catalog, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            var window = (Window)Program.Create("MainWindowView");
            Program.Set(window, "_settings", settings);
            Program.Set(window, "_agentCatalog", catalog);
            window.Position = new PixelPoint(-3000, 40);
            window.ShowActivated = false;

            try
            {
                window.Show();
                Program.Pump((Task)Program.Field(window, "_startupTask"), 60);
                Ready();
                var first = Program.Field(window, "_activeProject");
                var firstBrowser = Program.Field(window, "_studio");
                var firstFiles = first.GetType().GetProperty("Files")!.GetValue(first)!;
                var exportState = firstFiles.GetType().GetProperty("State")!.GetValue(firstFiles)!;
                Check((bool)exportState.GetType().GetProperty("CanExport")!.GetValue(exportState)!, "Native engine attachment enables uploads without a browser folder connection");
                using (var layoutImage = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height)))
                {
                    layoutImage.Render(window);
                    layoutImage.Save(Path.Combine(AppContext.BaseDirectory, "native-game-layout.png"));
                }

                var frame = (Border)first.GetType().GetProperty("GameFrame")!.GetValue(first)!;
                Check(frame.BorderThickness == new Thickness(1, 0, 1, 1)
                    && frame.CornerRadius.BottomLeft == 8 && frame.CornerRadius.BottomRight == 8,
                    "Game tab page has continuous side/bottom outline and rounded bottom corners");

                var firstId = (string)first.GetType().GetProperty("Id")!.GetValue(first)!;
                var tabs = (Control)Program.Field(window, "_gameTabs");
                Check(tabs.GetVisualDescendants().OfType<Button>().Any(item => AutomationProperties.GetAutomationId(item) == "GameTab-" + firstId),
                    "The real app publishes restored game sessions into native tabs");

                var newTask = Native("new", "");
                Program.Pump(Task.Delay(80));
                var dialog = window.OwnedWindows.Single(item => item.Title == "New game");
                dialog.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NewGameFresh")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(80));
                dialog.GetVisualDescendants().OfType<TextBox>().Single(input => AutomationProperties.GetAutomationId(input) == "NativeNewGameName").Text = "Created natively";
                FindButton(dialog, "Create game").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(newTask, 60);
                Ready();
                Check(File.Exists(Path.Combine(folder, "Workspace", "games", "Created natively", "game.html")), "Native New creates only inside the isolated workspace");
                Check(((IList)Program.Field(window, "_projects")).Count == 2, "New game opens a retained second native session");
                var second = Program.Field(window, "_activeProject");
                var secondId = (string)second.GetType().GetProperty("Id")!.GetValue(second)!;

                Program.Pump(Native("select", firstId), 30);
                Check(ReferenceEquals(Program.Field(window, "_studio"), firstBrowser), "Native switching reuses the original index webview");
                Program.Pump(Native("select", secondId), 30);
                Ready();
                Checkpoint("before-settings");
                var settingsTask = Native("settings", secondId);
                Checkpoint("after-settings-request");
                Program.Pump(Task.Delay(100));
                Checkpoint("after-settings-delay");
                dialog = window.OwnedWindows.Single(item => item.Title == "Game settings");
                Checkpoint("found-settings-dialog");
                Check(dialog.GetVisualDescendants().OfType<Button>().Any(button => button.IsVisible
                    && AutomationProperties.GetName(button) == "Close Game settings"),
                    "Game settings has the standard round top-right close action");
                Check(dialog.GetVisualDescendants().OfType<TextBlock>().All(item => item.Text is not ("Back" or "Cancel")),
                    "Game settings relies on the header close action");
                foreach (var caption in new[] { "Publish", "Manage saves", "Rename and reload", "Delete game" })
                {
                    var action = FindButton(dialog, caption);
                    var group = (Control)action.Content!;
                    var position = group.TranslatePoint(default, action)!.Value;
                    Check(Math.Abs(position.X + group.Bounds.Width / 2 - action.Bounds.Width / 2) < 1
                        && Math.Abs(position.Y + group.Bounds.Height / 2 - action.Bounds.Height / 2) < 1,
                        caption + " icon/text contents are centred in the button");
                }
                var rename = dialog.GetVisualDescendants().OfType<TextBox>().Single();
                rename.Text = "Renamed natively";
                using (var image = new RenderTargetBitmap(new PixelSize((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height)))
                {
                    Checkpoint("before-settings-render");
                    image.Render(dialog);
                    Checkpoint("after-settings-render");
                    image.Save(Path.Combine(AppContext.BaseDirectory, "native-game-settings-real.png"));
                }
                Checkpoint("before-rename-click");
                FindButton(dialog, "Rename and reload").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Checkpoint("after-rename-click");
                for (var attempt = 0; attempt < 400 && settingsTask.IsCompleted == false; attempt++)
                    Program.Pump(Task.Delay(25));
                if (settingsTask.IsCompleted == false)
                {
                    var displayed = string.Join(" | ", dialog.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text));
                    Call(dialog, "Complete");
                    throw new InvalidOperationException(
                        "Native rename did not finish: " + displayed);
                }
                Checkpoint("before-settings-completion");
                Program.Pump(settingsTask, 60);
                Checkpoint("settings-completed");
                Ready();
                Check(File.Exists(Path.Combine(folder, "Workspace", "games", "Renamed natively", "game.html"))
                    && Directory.Exists(Path.Combine(folder, "Workspace", "games", "Created natively")) == false,
                    "Native settings uses the existing guarded rename transaction and reloads the correct game");
                Check(ReferenceEquals(second, Program.Field(window, "_activeProject")), "Rename retains the native session identity");
                Check(File.Exists(Path.Combine(gameFolder, "game.html")), "Renaming the second game leaves the first game untouched");

                var openTask = Native("open", "");
                Program.Pump(Task.Delay(150));
                dialog = window.OwnedWindows.Single(item => item.Title == "Open game");
                FindButton(dialog, "Fixture").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(openTask, 60);
                Check(ReferenceEquals(firstBrowser, Program.Field(window, "_studio")), "Native Open activates an already retained game without recreating its browser");
                Check(((IList)Program.Field(window, "_projects")).Count == 2, "Opening an existing tab does not create duplicate sessions");
            }
            finally
            {
                window.Close();
                for (var attempt = 0; attempt < 300 && (bool)Program.Field(window, "_closeReady") == false; attempt++)
                    Program.Pump(Task.Delay(50));

                Check((bool)Program.Field(window, "_closeReady"), "The isolated native workspace drains and closes cleanly");
            }

            void Checkpoint(string step)
                => File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "workspace-live-checkpoints.txt"), DateTime.UtcNow.ToString("O") + " " + step + "\n");

            Task Native(string action, string id)
                => (Task)Call(window, "HandleNativeGameActionAsync", action, id)!;

            void Ready()
            {
                for (var attempt = 0; attempt < 200; attempt++)
                {
                    var browser = Program.Field(window, "_studio");
                    var controller = Program.Field(browser, "_controller") as CoreWebView2Controller;
                    if (controller != null)
                    {
                        var read = controller.CoreWebView2.ExecuteScriptAsync("!!window.gameStudioShell?.currentProject && !!window.gameStudioShell.currentProject() && window.gameStudioShell.canReload()");
                        Program.Pump(read, 10);
                        if (read.Result == "true")
                            return;
                    }
                    Program.Pump(Task.Delay(50));
                }
                throw new InvalidOperationException(
                    "The isolated game shell did not become ready.");
            }
        }

        private static Button FindButton(Window dialog, string caption)
            => dialog.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Content, caption)
                || item.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == caption));

        private static object? Call(object owner, string method, params object[] args)
            => owner.GetType().GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, args);

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
