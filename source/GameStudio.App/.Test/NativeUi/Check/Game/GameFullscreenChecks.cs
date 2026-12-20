using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class GameFullscreenChecks
    {
        public static void Run()
        {
            var source = new DirectoryInfo(AppContext.BaseDirectory);
            while (File.Exists(Path.Combine(source.FullName, "GameStudio.sln")) == false)
            {
                source = source.Parent
                    ?? throw new DirectoryNotFoundException(
                        "Source checkout missing.");
            }

            var repo = source.FullName;
            var folder = Path.Combine(AppContext.BaseDirectory, "fullscreen-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            var gameFolder = Path.Combine(folder, "Workspace", "games", "Fixture");
            Directory.CreateDirectory(gameFolder);

            var shell = Environment.GetEnvironmentVariable("GAMESTUDIO_SHELL_HTML")
                ?? Path.Combine(repo, "source", "GameStudio.Content", "Data", "index.html");

            File.Copy(shell, Path.Combine(folder, "Data", "index.html"));
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Template", "game-template.html"), Path.Combine(gameFolder, "game.html"));
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Template", "game-template.html"), Path.Combine(folder, "Data", "Template", "game-template.html"));
            var settings = Program.Create("AppSettings", Path.Combine(folder, "Workspace"));

            FixtureFolders.Use(folder);
            Call(settings, "SaveOpenGames", folder, new[] { "Fixture" }, "Fixture");
            var store = Program.Create("AgentCatalogStore", Path.Combine(folder, "Workspace"));

            var agent = Program.Create("AgentDefinitionDto", "fixture", "Offline", "favicon", "https://fullscreen.invalid/", "No provider loaded", true, "", Array.Empty<string>());

            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            Call(store, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            var window = (Window)Program.Create("MainWindowView");
            Program.Set(window, "_settings", settings);
            Program.Set(window, "_agentCatalog", store);
            window.Position = new PixelPoint(-3000, 40);
            window.ShowActivated = false;

            try
            {
                window.Show();
                Program.Pump((Task)Program.Field(window, "_startupTask"), 60);
                var browser = Program.Field(window, "_studio");
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                Until("!!window.gameStudioShell&&document.getElementById('gameFrame').srcdoc.length>0");
                Until("document.getElementById('editorModeBtn').getAttribute('aria-checked')==='true'");
                WaitNativeMode(true);
                Program.Pump((Task)Call(browser, "SetProjectBusyAsync", false, true)!, 15);
                Check(Read("!document.getElementById('authoringRisk')") == "true"
                    && browser.GetType().GetEvent("AuthoringRiskChangedEvt") == null, "Awaited diff has no reload warning in Editor mode");
                Read("document.getElementById('publishedModeBtn').click()");
                WaitNativeMode(false);
                Check(Read("!document.getElementById('authoringRisk')") == "true", "Published mode has no reload warning");
                Check((bool)Program.Field(browser, "_projectChangesAtRisk"), "Published mode preserves the underlying source-update risk");
                Program.Pump((Task)Call(browser, "SetProjectBusyAsync", false, false)!, 15);
                Program.Pump((Task)Call(browser, "SetProjectBusyAsync", false, true)!, 15);
                Check(Read("!document.getElementById('authoringRisk')") == "true", "Starting a diff in Published mode does not add a warning");
                Read("document.getElementById('editorModeBtn').click()");
                WaitNativeMode(true);
                Check(Read("!document.getElementById('authoringRisk')") == "true", "Entering Editor during an awaited diff does not add a warning");
                Program.Pump((Task)Call(browser, "SetProjectBusyAsync", false, false)!, 15);
                Check(Read("!document.getElementById('authoringRisk')") == "true", "Completing source work leaves the retired warning absent");

                void WaitNativeMode(bool editor)
                {
                    for (var attempt = 0; attempt < 100; attempt++)
                    {
                        if ((bool)Program.Field(browser, "_gameEditorMode") == editor)
                            return;

                        Program.Pump(Task.Delay(50));
                    }

                    throw new InvalidOperationException(
                        "Native confirmed mode did not update.");
                }

                Read("window.fixtureFrame=document.getElementById('gameFrame');window.fixturePage=true");
                Check(Read("!document.querySelector('#studioPane,#studioRail,#workspaceDivider')") == "true",
                    "The HTML wrapper has neither sidebar form nor its divider");
                var originalWindowState = window.WindowState;
                Call(window, "SetApplicationFullscreen", true);
                Check((bool)Program.Field(browser, "_applicationFullscreen"), "App fullscreen arms Escape in the retained game WebView");
                Call(window, "SetGameFullscreen", true);
                Call(window, "SetGameFullscreen", false);
                Check(window.WindowState == WindowState.FullScreen && (bool)Program.Field(window, "_applicationFullscreen"),
                    "Leaving game-only fullscreen restores the surrounding app fullscreen");
                var appEscape = (Action)browser.GetType().GetField("ApplicationEscapeRequestedEvt", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(browser)!;
                appEscape();
                Check(window.WindowState == originalWindowState && (bool)Program.Field(browser, "_applicationFullscreen") == false,
                    "The game WebView's app Escape event restores the original window state");

                Read("document.getElementById('gameFullscreenBtn').focus();document.getElementById('gameFullscreenBtn').click()");
                Until("document.body.classList.contains('game-only')");
                Check(Read("document.activeElement===document.getElementById('gameFrame')") == "true",
                    "The HTML fullscreen control returns focus to the game");
                Check(window.WindowState == WindowState.FullScreen, "Native window enters fullscreen");
                Check(Read("document.getElementById('gameModeControls').getBoundingClientRect().height===0&&!document.getElementById('authoringRisk')") == "true",
                    "Native fullscreen hides all surrounding shell controls");
                Call(window, "SetGameFullscreen", false);
                Until("!document.body.classList.contains('game-only')");
                Check(Read("document.getElementById('gameFrame')===fixtureFrame") == "true", "Exiting retains the original game iframe");
                Check(Read("document.getElementById('gameModeControls').getBoundingClientRect().height>0") == "true", "Exiting restores mode controls");
                Call(window, "SetGameFullscreen", true);
                Until("document.body.classList.contains('game-only')");
                Call(window, "SetGameFullscreen", false);
                Until("!document.body.classList.contains('game-only')");
                Check(Read("document.getElementById('gameFrame').getAttribute('sandbox')") == "\"allow-scripts allow-pointer-lock\"", "Sandbox permissions are unchanged after fullscreen round trip");

                string Read(string script)
                {
                    var task = core.ExecuteScriptAsync(script);
                    Program.Pump(task, 15);

                    return task.Result;
                }

                void Until(string script)
                {
                    for (var attempt = 0; attempt < 100; attempt++)
                    {
                        if (Read(script) == "true")
                            return;

                        Program.Pump(Task.Delay(50));
                    }

                    throw new InvalidOperationException(
                        "Fullscreen condition timed out: " + script);
                }
            }
            finally
            {
                window.Close();
                for (var attempt = 0; attempt < 300 && (bool)Program.Field(window, "_closeReady") == false; attempt++)
                    Program.Pump(Task.Delay(50));

                Check((bool)Program.Field(window, "_closeReady"), "Private fullscreen fixture shuts down cleanly");
            }
        }

        private static object? Call(object owner, string name, params object[] args)
            => owner.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, args);

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
