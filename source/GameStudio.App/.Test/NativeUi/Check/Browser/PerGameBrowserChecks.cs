using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class PerGameBrowserChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "per-game-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Prepare(root);
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "Data", "index.html"), "<!doctype html>");
            foreach (var name in new[] { "Alpha", "Beta" })
            {
                var folder = Path.Combine(root, "Workspace", "games", name);
                Directory.CreateDirectory(folder);
                File.Copy(Path.Combine(root, "Data", "Template", "game-template.html"), Path.Combine(folder, "game.html"));
            }

            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            var store = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));
            var agentType = settings.GetType().Assembly.GetType("GameStudio.App.AgentDefinitionDto")!;
            var agents = Array.CreateInstance(agentType, 2);
            var ids = new[] { "one", "two" };
            for (var index = 0; index < ids.Length; index++)
                agents.SetValue(Program.Create("AgentDefinitionDto", ids[index], ids[index], "favicon", "https://example.invalid/", "Private fixture", false, "", Array.Empty<string>()), index);

            Call(store, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            Call(settings, "SaveLastAgent", "one");

            var factory = (Task)settings.GetType().Assembly.GetType("GameStudio.App.AiBrowserTabsView")!
                .GetMethod("CreateAsync")!.Invoke(null, new object[] { new Border(), store, settings, true })!;

            Program.Pump(factory);
            var providers = Property(factory, "Result");
            var main = Program.Create("MainWindowView");
            var alphaFiles = Program.Create("ProjectFilesProxy", root, true, "Alpha", true);
            var betaFiles = Program.Create("ProjectFilesProxy", root, true, "Beta", true);
            Set(alphaFiles, "_connected", true);
            Set(betaFiles, "_connected", true);
            Call(alphaFiles, "PublishState");
            Call(betaFiles, "PublishState");
            var alpha = Program.Create("ProjectSessionView", alphaFiles);
            var beta = Program.Create("ProjectSessionView", betaFiles);
            var selectionGate = (SemaphoreSlim)Field(Field(main, "_selection"), "_gate");
            var selectionHeld = false;
            object? simulated = null;

            try
            {
                Check(Property(providers, "ActiveBrowser") == null, "Scoped startup creates no global agent page");
                Set(main, "_providers", providers);
                Set(main, "_workspaceRoot", root);
                Set(main, "_settings", settings);
                Set(main, "_browserDivider", Program.Create("StudioSplitterView", GridResizeDirection.Columns));
                var projects = (IList)Field(main, "_projects");
                projects.Add(alpha);
                projects.Add(beta);
                var parent = (Panel)Field(main, "_browsers");
                parent.Children.Add((Control)Property(alpha, "Layout"));
                parent.Children.Add((Control)Property(beta, "Layout"));
                ((Control)Property(beta, "Layout")).IsVisible = false;
                var selection = main.GetType().GetMethod("OnAgentSelectionChanged", BindingFlags.NonPublic | BindingFlags.Instance)!;
                providers.GetType().GetEvent("SelectionChangedEvt")!.AddEventHandler(providers, Delegate.CreateDelegate(typeof(Action), main, selection));
                Activate(alpha);
                var camera = (Avalonia.Controls.Primitives.ToggleButton)Field(main, "_screenshot");
                Check(camera.IsChecked == true, "A game without a camera preference starts with screenshots on");
                camera.IsChecked = false;
                var alphaOne = Property(providers, "ActiveBrowser");
                ((TextBox)Property(alpha, "Prompt")).Text = "Alpha draft";
                Call(providers, "RestoreSelection", "two");
                var alphaTwo = Property(providers, "ActiveBrowser");
                Call(betaFiles, "SaveLastAgent", "one");
                beta.GetType().GetProperty("LastAgentId")!.SetValue(beta, "one");
                Activate(beta);
                Check(camera.IsChecked == true, "Switching games restores that game's independent camera preference");
                var betaOne = Property(providers, "ActiveBrowser");
                ((TextBox)Property(beta, "Prompt")).Text = "Beta draft";
                Check(ReferenceEquals(alphaOne, betaOne) == false, "Same agent in two games has distinct retained page instances");
                Check(((IDictionary)Property(beta, "AgentBrowsers")).Count == 1, "Unvisited agent pages stay lazy");
                Activate(alpha);
                Check(camera.IsChecked == false, "Returning restores the first game's camera-off choice");
                Check(ReferenceEquals(Property(providers, "ActiveBrowser"), alphaTwo), "Returning restores the last selected agent and exact retained page");
                Check(((TextBox)Field(main, "_prompt")).Text == "Alpha draft", "Game switching restores its own prompt draft");

                var promptMode = Enum.Parse(main.GetType().Assembly.GetType("GameStudio.App.PromptRequestModeEnum")!, "PromptOnly");
                Call(Property(alpha, "Workspace"), "SelectMode", promptMode);
                ((TextBox)Call(Property(alpha, "Workspace"), "InputFor", promptMode)!).Text = "Private plain draft";
                Set(main, "_prompt", Property(Property(alpha, "Workspace"), "ActiveInput"));
                Check(selectionGate.Wait(0), "The native selection gate starts available");
                selectionHeld = true;
                var paused = (Task)Call(main, "ActivateGameAsync", beta)!;
                Check(paused.IsCompleted == false && ReferenceEquals(Field(main, "_activeProject"), alpha)
                    && ReferenceEquals(Field(main, "_projectFiles"), alphaFiles)
                    && ReferenceEquals(Field(providers, "_promptWorkspace"), Property(alpha, "Workspace")),
                    "Paused native admission retains one coherent outgoing game, prompt and file owner");
                Check(((Button)Field(Field(main, "_postingBar"), "_startActivity")).IsEnabled == false, "Posting and Start activity are disabled during switching");
                Call(providers, "RestoreSelection", "one");
                Check(Equals(Property(providers, "SelectedAgentId"), "two"), "Agent selection cannot leak into a half-prepared switch");
                var rejectedPost = (Task)Call(main, "PostPlainPromptAsync")!;
                Check(rejectedPost.IsCompletedSuccessfully && (bool)Field(main, "_handoffBusy") == false
                    && ((Control)Field(Field(main, "_postingBar"), "_plainPrompt")).IsEnabled == false,
                    "Text-only posting is rejected and disabled during a prepared switch");
                var back = (Task)Call(main, "ActivateGameAsync", alpha)!;
                selectionGate.Release();
                selectionHeld = false;
                Program.Pump(Task.WhenAll(paused, back));
                Check(ReferenceEquals(Field(main, "_activeProject"), alpha) && ReferenceEquals(Property(providers, "ActiveBrowser"), alphaTwo),
                    "Rapid Alpha-Beta-Alpha requests discard the superseded transition");
                Activate(beta);
                Check(ReferenceEquals(Field(main, "_projectFiles"), betaFiles)
                    && ReferenceEquals(Field(main, "_activities"), Property(beta, "Activities"))
                    && ReferenceEquals(Field(main, "_sourceInventory"), Property(beta, "Inventory"))
                    && ReferenceEquals(Field(main, "_applicationGate"), Property(beta, "ApplicationGate"))
                    && ReferenceEquals(Field(main, "_promptHistory"), Property(beta, "History"))
                    && ((TextBox)Field(main, "_prompt")).Text == "Beta draft", "Successful commit publishes all destination owners together");

                var packet = Program.Create("ProjectPacketDto", Array.Empty<string>(), "", "", "diff-private", "Alpha");

                simulated = Program.Create("DiffImportSession", alphaOne, Property(alpha, "Browser"), alphaFiles,
                    Program.Create("AppLog", root), "one", Property(alpha, "ApplicationGate"));

                Set(simulated, "<IsBusy>k__BackingField", true);
                ((IDictionary)Field(main, "_imports"))["private-task"] = simulated;
                ((IDictionary)Field(main, "_requestOwners"))["private-task"] = alpha;
                ((IDictionary)Property(alpha, "Requests"))["private-task"] = Program.Create("ProjectRequestModel", alphaOne, packet, "one");
                Call(main, "UpdatePostControls");
                Check(((Control)((IDictionary)Field(providers, "_indicators"))["one"]!).IsVisible == false,
                    "Another game's pending request does not mark this game's agent busy");
                Check((bool)Field(alphaOne, "_agentWorking"), "Hidden working page stays armed across game switches");
                Activate(alpha);
                Check(ReferenceEquals(Property(providers, "ActiveBrowser"), alphaTwo), "Running activity never overrides the game's remembered agent");
                Call(providers, "RestoreSelection", "one");
                Check(((Control)((IDictionary)Field(providers, "_indicators"))["one"]!).IsVisible,
                    "Busy indicator appears for its matching game and agent");
                Check(((Button)Field(Field(main, "_postingBar"), "_startActivity")).IsEnabled == false, "Start activity rejects the already-running game-agent pair");
                Activate(beta);
                Program.Pump((Task)Property(alpha, "SettingsCompletion"));
                Program.Pump((Task)Property(beta, "SettingsCompletion"));
                Check(Equals(Call(alphaFiles, "LoadIncludeScreenshot"), false) && Equals(Call(betaFiles, "LoadIncludeScreenshot"), true),
                    "Switching does not write the previous game's camera state into the destination XML");
                Check(Equals(Call(alphaFiles, "LoadLastAgent"), "one") && Equals(Call(betaFiles, "LoadLastAgent"), "one"), "Each game's last selected agent is persisted independently");
                Call(providers, "RestoreSelection", "two");
                Program.Pump((Task)Property(beta, "SettingsCompletion"));
                Check(Equals(Call(alphaFiles, "LoadLastAgent"), "one") && Equals(Call(betaFiles, "LoadLastAgent"), "two"), "One game's preference cannot overwrite another game's preference");
                var identity = Call(alphaFiles, "ListenerId", "one");
                Call(providers, "ForgetProject", beta);
                Check(((IDictionary)Property(beta, "AgentBrowsers")).Count == 0 && ((IDictionary)Property(alpha, "AgentBrowsers")).Count == 2,
                    "Closing a game closes only its own agent pages");
                Check(Equals(identity, Call(alphaFiles, "ListenerId", "one")), "Closing another game leaves stable listener identity intact");
                Check(new[] { alphaOne, alphaTwo, betaOne }.All(page => Path.GetFileName((string)Field(page, "_profilePath")) == "AI"),
                    "All game-agent pages retain the existing shared login profile");
            }
            finally
            {
                if (selectionHeld)
                    selectionGate.Release();
                ((IDictionary)Field(main, "_imports")).Clear();
                ((IDictionary)Field(main, "_requestOwners")).Clear();
                ((IDisposable?)simulated)?.Dispose();
                Call(providers, "CloseBrowsers");
                ((IDisposable)Field(main, "_clipboard")).Dispose();
                ((IDisposable)Field(main, "_applicationCover")).Dispose();
                foreach (var project in new[] { alpha, beta })
                {
                    Program.Pump((Task)Property(project, "SettingsCompletion"));
                    Call(Property(project, "Browser"), "CloseBrowser");
                    ((IDisposable)Property(project, "ActivityPane")).Dispose();
                    ((IDisposable)Property(project, "Inventory")).Dispose();
                    ((IDisposable)Property(project, "Files")).Dispose();
                }
            }

            void Activate(object project)
                => Program.Pump((Task)Call(main, "ActivateGameAsync", project)!);
        }

        public static void RunLive()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "per-game-live-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(root);
            Directory.CreateDirectory(root);
            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            var store = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));
            var agent = Program.Create("AgentDefinitionDto", "fixture", "Fixture", "favicon", "https://per-game.invalid/", "Local fixture", false, "", Array.Empty<string>());
            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            Call(store, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));

            var factory = (Task)settings.GetType().Assembly.GetType("GameStudio.App.AiBrowserTabsView")!
                .GetMethod("CreateAsync")!.Invoke(null, new object[] { new Border(), store, settings, true })!;

            Program.Pump(factory);
            var providers = Property(factory, "Result");
            var projects = new object[2];
            for (var index = 0; index < projects.Length; index++)
            {
                var directory = Path.Combine(root, "Game" + index);
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, "game.html"), "<!doctype html>");
                projects[index] = Program.Create("ProjectSessionView", Program.Create("ProjectFilesProxy", directory, false));
            }

            Call(providers, "BindProject", projects[0]);
            var first = Property(providers, "ActiveBrowser");
            var window = new Window { Width = 980, Height = 760, Content = (Control)providers, Position = new PixelPoint(-3000, 40), ShowActivated = false };
            window.Show();

            try
            {
                Program.Pump((Task)Property(first, "WhenInitialized"), 45);
                var firstController = (CoreWebView2Controller)Field(first, "_controller");
                var firstCore = firstController.CoreWebView2;
                firstCore.NavigateToString("<!doctype html><textarea id='draft'>Alpha unsent text</textarea><script>window.identity='alpha';</script>");
                Until(() => Read(firstCore, "window.identity") == "\"alpha\"");
                Call(providers, "BindProject", projects[1]);
                var second = Property(providers, "ActiveBrowser");
                Program.Pump((Task)Property(second, "WhenInitialized"), 45);
                var secondController = (CoreWebView2Controller)Field(second, "_controller");
                var secondCore = secondController.CoreWebView2;
                secondCore.NavigateToString("<!doctype html><textarea id='draft'>Beta unsent text</textarea><script>window.identity='beta';</script>");
                Until(() => Read(secondCore, "window.identity") == "\"beta\"");
                Program.Pump((Task)Field(first, "_suspensionTail"));
                Check(firstCore.IsSuspended && firstController.IsVisible == false, "Actual inactive idle agent is hidden and suspended");
                var pending = Array.CreateInstance(first.GetType(), 1);
                pending.SetValue(first, 0);
                Call(providers, "SetAwaiting", pending);
                Program.Pump((Task)Field(first, "_suspensionTail"));
                Check(firstCore.IsSuspended == false && firstController.IsVisible && ((Control)first).IsVisible == false,
                    "Actual background listener resumes while its native page stays hidden");
                Check(Read(firstCore, "document.visibilityState") == "\"visible\"", "Hidden pending page stays logically visible to provider scripts");
                Call(providers, "BindProject", projects[0]);
                Check(ReferenceEquals(Property(providers, "ActiveBrowser"), first) && ReferenceEquals(Field(first, "_controller"), firstController),
                    "Returning to a game retains its exact native controller");
                Check(Read(firstCore, "document.getElementById('draft').value") == "\"Alpha unsent text\"", "Actual page DOM and unsent draft survive switching");
                Call(providers, "BindProject", projects[1]);
                Check(Read(secondCore, "document.getElementById('draft').value") == "\"Beta unsent text\"", "Other game retains a separate DOM and draft");
                var empty = Array.CreateInstance(first.GetType(), 0);
                Call(providers, "SetAwaiting", empty);
                Program.Pump((Task)Field(first, "_suspensionTail"));
                Check(firstCore.IsSuspended && firstController.IsVisible == false, "Cancel/completion returns hidden agent to idle suspension");
                Check(firstCore.BrowserProcessId == secondCore.BrowserProcessId, "Two game-agent pages share the existing browser process/profile");
                Console.WriteLine("RESOURCE Local two-game fixture: retained agent pages=2; shared browser process=" + firstCore.BrowserProcessId
                    + "; browser working set=" + System.Diagnostics.Process.GetProcessById((int)firstCore.BrowserProcessId).WorkingSet64 + " bytes (not total renderer memory).");
                Call(providers, "ForgetProject", projects[0]);
                Check(Field(first, "_controller") == null && ReferenceEquals(Field(second, "_controller"), secondController),
                    "Closing one game releases its controller and preserves the other controller");
            }
            finally
            {
                Call(providers, "CloseBrowsers");
                window.Content = null;
                window.Close();
                foreach (var project in projects)
                {
                    Call(Property(project, "Browser"), "CloseBrowser");
                    ((IDisposable)Property(project, "ActivityPane")).Dispose();
                    ((IDisposable)Property(project, "Inventory")).Dispose();
                    ((IDisposable)Property(project, "Files")).Dispose();
                }
            }

            static string Read(CoreWebView2 core, string script)
            {
                var query = core.ExecuteScriptAsync(script);
                Program.Pump(query);

                return query.Result;
            }

            static void Until(Func<bool> ready)
            {
                var deadline = DateTime.UtcNow.AddSeconds(20);
                while (ready() == false)
                {
                    if (DateTime.UtcNow > deadline)
                        throw new TimeoutException("Local agent fixture did not load.");

                    Program.Pump(Task.Delay(20));
                }
            }
        }

        public static void RunCameraPersistence()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "camera-state-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var workspace = new GameStudio.Engine.ProjectWorkspace(Path.Combine(root, "Workspace"));
            var template = File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"));
            foreach (var name in new[] { "Alpha", "Beta" })
                Program.Pump(workspace.CreateAsync(name, template));

            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            Call(settings, "SaveOpenGames", root, new[] { "Alpha", "Beta" }, "Alpha");
            var store = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));
            var agent = Program.Create("AgentDefinitionDto", "fixture", "Offline camera fixture", "favicon", "https://camera.invalid/", "Private fixture", false, "", Array.Empty<string>());
            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            Call(store, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            Window? window = null;

            try
            {
                window = Open();
                var camera = (Avalonia.Controls.Primitives.ToggleButton)Field(window, "_screenshot");
                Check(camera.IsChecked == true, "New games default their prompt camera to on");
                camera.IsChecked = false;
                Activate("Beta");
                Check(camera.IsChecked == true, "The second game starts with its own camera-on choice");
                camera.IsChecked = false;
                camera.IsChecked = true;
                Activate("Alpha");
                Check(camera.IsChecked == false, "Returning restores the first game's camera-off choice before closing");
                Close();

                Check(File.ReadAllText(Path.Combine(root, "Workspace", "games", "Alpha", "studio", "studio-state.xml")).Contains("includeScreenshot=\"false\"", StringComparison.Ordinal)
                    && File.ReadAllText(Path.Combine(root, "Workspace", "games", "Beta", "studio", "studio-state.xml")).Contains("includeScreenshot=\"true\"", StringComparison.Ordinal),
                    "Application close drains both camera preferences into their own XML files");
                window = Open();
                camera = (Avalonia.Controls.Primitives.ToggleButton)Field(window, "_screenshot");
                Check(camera.IsChecked == false, "A fresh application window restores the active game's camera-off preference");
                Activate("Beta");
                Check(camera.IsChecked == true, "The restarted application's second game restores camera-on");
                Activate("Alpha");
                Check(camera.IsChecked == false, "Switching after restart keeps both camera choices independent");
                Close();

                Window Open()
                {
                    var main = (Window)Program.Create("MainWindowView");
                    window = main;
                    Set(main, "_settings", settings);
                    Set(main, "_agentCatalog", store);
                    main.Position = new PixelPoint(-3000, 40);
                    main.ShowActivated = false;
                    main.Show();
                    Program.Pump((Task)Field(main, "_startupTask"), 60);

                    return main;
                }

                void Activate(string name)
                {
                    var project = ((IEnumerable)Field(window!, "_projects")).Cast<object>().Single(item => (string)Property(item, "Name") == name);
                    Program.Pump((Task)Call(window!, "ActivateGameAsync", project)!, 30);
                }

                void Close()
                {
                    window!.Close();
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while ((bool)Field(window, "_closeReady") == false && clock.Elapsed.TotalSeconds < 30)
                        Program.Pump(Task.Delay(20));
                    Check((bool)Field(window, "_closeReady"), "The private camera fixture closes after draining settings");
                    window = null;
                }
            }
            finally
            {
                if (window != null)
                {
                    window.Close();
                    Program.Pump((Task)Call(window, "CloseProjectAsync")!, 30);
                }
                FixtureFolders.Delete(root);
            }
        }

        private static object Field(object owner, string name)
            => Program.Field(owner, name);

        private static void Set(object owner, string name, object value)
            => Program.Set(owner, name, value);

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object? Call(object owner, string name, params object[] arguments)
            => owner.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, arguments);

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
