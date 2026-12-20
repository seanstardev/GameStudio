using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class ApplyFocusChecks
    {
        internal static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "apply-focus-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var template = File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"));
            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));

            Program.Pump(workspace.CreateAsync("First", template));
            Program.Pump(workspace.CreateAsync("Second", template));
            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            Call(settings, "SaveOpenGames", root, new[] { "First", "Second" }, "Second");
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));

            var agent = Program.Create("AgentDefinitionDto", "fixture", "Offline", "favicon", "https://workspace.invalid/",
                "No provider loaded", true, "", Array.Empty<string>());

            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            Call(catalog, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            var window = (Window)Program.Create("MainWindowView");
            Program.Set(window, "_settings", settings);
            Program.Set(window, "_agentCatalog", catalog);
            window.Position = new PixelPoint(40, 40);

            try
            {
                window.Show();
                Program.Pump((Task)Program.Field(window, "_startupTask"), 60);
                window.Activate();
                Wait(() => window.IsActive, "Private fixture owns keyboard focus");
                var projects = ((IEnumerable)Program.Field(window, "_projects")).Cast<object>().ToArray();
                var first = projects.Single(project => (string)Property(project, "Name") == "First");
                var selected = projects.Single(project => (string)Property(project, "Name") == "Second");
                var browser = Property(selected, "Browser");
                Program.Pump((Task)Property(browser, "WhenInitialized"), 60);
                Wait(() => (string)Program.Field(browser, "_gameStartupPhase") == "ready", "Selected game is ready", 60);
                var controller = (CoreWebView2Controller)Program.Field(browser, "_controller");
                var cover = Program.Field(window, "_applicationCover");
                var firstBusy = (Func<bool, Task>)Program.Field(Property(first, "Browser"), "ApplicationBusyRequestedEvt");
                var selectedBusy = (Func<bool, Task>)Program.Field(browser, "ApplicationBusyRequestedEvt");

                var tab = window.GetVisualDescendants().OfType<Button>().Single(button =>
                    AutomationProperties.GetAutomationId(button) == "GameTab-" + Property(selected, "Id"));

                tab.Focus();
                Program.Pump(firstBusy(true));
                Program.Pump(selectedBusy(true));
                Program.Pump(firstBusy(false));

                Check((bool)Property(cover, "IsBusy"), "First completion retains another project's Apply cover");

                Program.Pump(selectedBusy(false));
                Focused(controller, "Final overlapping Apply returns focus to the selected game");

                tab.Focus();
                Program.Pump(firstBusy(true));
                Program.Pump(firstBusy(false));
                Focused(controller, "A background game's Apply completion focuses the current game");
                Check(ReferenceEquals(Program.Field(window, "_activeProject"), selected), "Completion never selects the applying game's tab");
            }
            finally
            {
                window.Close();
                Wait(() => (bool)Program.Field(window, "_closeReady"), "Private game sessions drain before closing", 60);
            }
        }

        private static void Focused(CoreWebView2Controller controller, string message)
        {
            Wait(() =>
            {
                var result = controller.CoreWebView2.ExecuteScriptAsync("document.hasFocus() && document.activeElement?.id === 'gameFrame'");
                Program.Pump(result);

                return result.Result == "true";
            }, message);
        }

        private static void Wait(Func<bool> condition, string message, int seconds = 30)
        {
            var deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (condition() == false && DateTime.UtcNow < deadline)
                Program.Pump(Task.Delay(25));

            Check(condition(), message);
        }

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object? Call(object owner, string method, params object[] arguments)
            => owner.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(owner, arguments);

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
