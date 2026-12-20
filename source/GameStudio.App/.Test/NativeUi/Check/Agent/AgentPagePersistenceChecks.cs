using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class AgentPagePersistenceChecks
    {
        public static void Run(int focusRounds = 1, bool recoveryOnly = false)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "agent-pages-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));
            var template = File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"));
            foreach (var name in new[] { "Alpha", "Beta" })
                Program.Pump(workspace.CreateAsync(name, template));

            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            var store = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));
            var type = settings.GetType().Assembly.GetType("GameStudio.App.AgentDefinitionDto")!;
            var agents = Array.CreateInstance(type, 2);
            for (var index = 0; index < agents.Length; index++)
                agents.SetValue(Program.Create("AgentDefinitionDto", "agent" + index, "Agent " + index, "favicon",
                    "https://agent-pages.invalid/start" + index, "Offline fixture", false, "", Array.Empty<string>()), index);

            Call(store, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            Call(settings, "SaveOpenGames", root, new[] { "Alpha", "Beta" }, "Alpha");
            Window? window = null;

            try
            {
                Open();
                var providers = Field(window!, "_providers");
                var alpha = Project("Alpha");
                var beta = Project("Beta");
                var browser = Property(providers, "ActiveBrowser");
                var core = Prepare(browser);
                Navigate(core, "https://agent-pages.invalid/thread/alpha?a=1&b=2#latest");
                if (recoveryOnly)
                {
                    CheckRecovery(providers, browser);
                    return;
                }

                var spa = core.ExecuteScriptAsync("history.pushState({},'', '/thread/alpha-spa?x=1&y=2#last')");
                Program.Pump(spa);
                Program.Pump((Task)Property(alpha, "SettingsCompletion"));
                Check(Page(alpha, "agent0").EndsWith("/thread/alpha-spa?x=1&y=2#last", StringComparison.Ordinal),
                    "SPA thread URLs are captured through actual WebView2 source events");
                var alphaPage = Page(alpha, "agent0");

                EventHandler<CoreWebView2NavigationStartingEventArgs> cancel = (_, args) =>
                {
                    if (args.Uri == "https://agent-pages.invalid/cancelled")
                        args.Cancel = true;
                };

                core.NavigationStarting += cancel;
                Navigate(core, "https://agent-pages.invalid/cancelled", false);
                core.NavigationStarting -= cancel;
                Check(Page(alpha, "agent0") == alphaPage, "Cancelled navigation does not overwrite a successful conversation bookmark");

                Activate(beta);
                var betaBrowser = Property(providers, "ActiveBrowser");
                Navigate(Prepare(betaBrowser), "https://agent-pages.invalid/thread/beta");
                // A late event from an inactive page must still target its original game.
                Call(browser, "ReportAgentPage", "https://agent-pages.invalid/thread/alpha-background");
                Program.Pump((Task)Property(alpha, "SettingsCompletion"));
                Program.Pump((Task)Property(beta, "SettingsCompletion"));
                Check(Page(alpha, "agent0").EndsWith("alpha-background", StringComparison.Ordinal)
                    && Page(beta, "agent0").EndsWith("/thread/beta", StringComparison.Ordinal),
                    "Inactive page updates remain with their original game");

                Call(providers, "RestoreSelection", "agent1");
                var other = Property(providers, "ActiveBrowser");
                Navigate(Prepare(other), "https://agent-pages.invalid/thread/beta-second-agent");
                Close();
                Open();
                providers = Field(window!, "_providers");
                alpha = Project("Alpha");
                beta = Project("Beta");
                Activate(alpha);
                browser = Property(providers, "ActiveBrowser");
                Check((string)Field(browser, "_pendingUrl") == "https://agent-pages.invalid/thread/alpha-background",
                    "Fresh application startup restores the first game's saved conversation");
                Activate(beta);
                other = Property(providers, "ActiveBrowser");
                Check((string)Property(providers, "SelectedAgentId") == "agent1"
                    && (string)Field(other, "_pendingUrl") == "https://agent-pages.invalid/thread/beta-second-agent",
                    "Restart restores each game's selected agent and independent conversation");

                var buttons = (IDictionary)Field(providers, "_buttons");
                var menu = ((Button)buttons["agent1"]!).ContextMenu!;
                var reload = menu.ItemsSource!.OfType<MenuItem>().Single(item => Equals(item.Header, "Reload page"));
                var inactiveMenu = ((Button)buttons["agent0"]!).ContextMenu!;
                Check(inactiveMenu.ItemsSource!.OfType<MenuItem>().Single(item => Equals(item.Header, "Reload page")).IsEnabled == false,
                    "Reload is disabled for a retained agent browser that is not currently shown");
                var beforeReload = (string)Field(other, "_pendingUrl");
                Call(providers, "SetOccluded", true);
                Check(reload.IsEnabled == false, "Reload disables when the selected browser is hidden");
                reload.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check((string)Field(other, "_pendingUrl") == beforeReload, "A stale reload click cannot navigate a hidden browser");
                Call(providers, "SetOccluded", false);
                Check(reload.IsEnabled, "Reload re-enables when the selected browser is shown again");
                reload.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check((string)Field(other, "_pendingUrl") == "https://agent-pages.invalid/start1",
                    "Reload page opens the configured Website URL instead of refreshing the saved chat");
                Check((Uri)Call(beta, "AgentPage", "agent1", "https://agent-pages.invalid/new-default")!
                    == new Uri("https://agent-pages.invalid/new-default"), "Changing configured Website URL invalidates its old bookmark");
                var startupFaults = new ConcurrentQueue<string>();
                foreach (var project in new[] { alpha, beta })
                    Property(project, "Browser").GetType().GetEvent("GameStartupChangedEvt")!.AddEventHandler(
                        Property(project, "Browser"), new Action<string>(message =>
                        {
                            if (message.StartsWith("Game startup failed", StringComparison.Ordinal))
                                startupFaults.Enqueue(message);
                        }));

                window!.Position = new PixelPoint(30, 30);
                window.Activate();
                Until(() => window.IsActive);
                var alphaFrame = PrepareGameFrame(window, alpha);
                var betaFrame = PrepareGameFrame(window, beta);
                for (var round = 0; round < focusRounds; round++)
                {
                    VerifyTabFocus(window, alpha, alphaFrame);
                    VerifyTabFocus(window, beta, betaFrame);
                }
                VerifyTabFocus(window, alpha, alphaFrame);
                VerifyInactiveFocusGuard(window, alpha, alphaFrame);
                Check(startupFaults.IsEmpty, "Reload and tab focus produce no retired-document startup faults");
                Call(beta, "RememberAgentPage", "agent0", "https://agent-pages.invalid/start0", alphaPage);
                Program.Pump((Task)Property(beta, "SettingsCompletion"));
                beta.GetType().GetProperty("Closing")!.SetValue(beta, true);
                Call(beta, "RememberAgentPage", "agent0", "https://agent-pages.invalid/start0", "https://agent-pages.invalid/too-late");
                Check(Page(beta, "agent0") == alphaPage, "Closing games reject late navigation writes");
                beta.GetType().GetProperty("Closing")!.SetValue(beta, false);
                Close();
            }
            finally
            {
                if (window != null)
                    Close();
            }

            void Open()
            {
                window = (Window)Program.Create("MainWindowView");
                Set(window, "_settings", settings);
                Set(window, "_agentCatalog", store);
                window.Position = new PixelPoint(-3000, 40);
                window.ShowActivated = false;
                window.Show();
                Program.Pump((Task)Field(window, "_startupTask"), 60);
            }

            object Project(string name)
                => ((IEnumerable)Field(window!, "_projects")).Cast<object>().Single(project => Equals(Property(project, "Name"), name));

            void Activate(object project)
                => Program.Pump((Task)Call(window!, "ActivateGameAsync", project)!, 30);

            void Close()
            {
                window!.Close();
                Until(() => (bool)Field(window, "_closeReady"));
                window = null;
            }
        }

        private static void VerifyTabFocus(Window window, object project, CoreWebView2Frame frame)
        {
            window.Activate();
            Until(() => window.IsActive);

            var tab = window.GetVisualDescendants().OfType<Button>().Single(button =>
                AutomationProperties.GetAutomationId(button) == "GameTab-" + Property(project, "Id"));

            tab.Focus();
            tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => ReferenceEquals(Field(window, "_activeProject"), project));
            VerifyGameInput(window, project, frame, "tab selection");
        }

        private static void VerifyGameInput(Window window, object project, CoreWebView2Frame frame, string action)
        {
            var game = Property(project, "Browser");
            var core = ((CoreWebView2Controller)Field(game, "_controller")).CoreWebView2;

            try
            {
                Until(() =>
                {
                    var focus = core.ExecuteScriptAsync("document.hasFocus() && document.activeElement?.id === 'gameFrame'");
                    Program.Pump(focus);

                    return focus.Result == "true";
                });
            }
            catch
            {
                var focus = core.ExecuteScriptAsync("({focus:document.hasFocus(),element:document.activeElement?.id,tag:document.activeElement?.tagName,hidden:document.hidden})");
                Program.Pump(focus);
                var controller = (CoreWebView2Controller)Field(game, "_controller");
                Console.WriteLine("FOREGROUND " + ForegroundState(window));
                Console.WriteLine($"FOCUS failed {Property(project, "Name")}: {focus.Result}; ownerActive={window.IsActive}, inactive={Field(game, "_projectInactive")}, visible={((Control)game).IsEffectivelyVisible}, focusable={((Control)game).Focusable}, controllerVisible={controller.IsVisible}, focused={window.FocusManager?.GetFocusedElement()?.GetType().Name}");

                throw;
            }

            Check(ReferenceEquals(Field(window, "_activeProject"), project), action + " focuses " + Property(project, "Name") + " for immediate keyboard play");
            var listening = frame.ExecuteScriptAsync("window.fixtureTabKey='';addEventListener('keydown',e=>window.fixtureTabKey=e.key,{once:true});true");
            Program.Pump(listening);
            Program.Pump(core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"keyDown\",\"key\":\"ArrowLeft\",\"code\":\"ArrowLeft\",\"windowsVirtualKeyCode\":37}"));
            Program.Pump(core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"keyUp\",\"key\":\"ArrowLeft\",\"code\":\"ArrowLeft\",\"windowsVirtualKeyCode\":37}"));
            var received = frame.ExecuteScriptAsync("window.fixtureTabKey==='ArrowLeft'");
            Program.Pump(received);
            Check(received.Result == "true", "Keyboard input reaches the selected " + Property(project, "Name") + " game after " + action);
        }

        private static void VerifyInactiveFocusGuard(Window window, object project, CoreWebView2Frame frame)
        {
            var prompt = (Control)Field(window, "_prompt");
            prompt.Focus();
            Until(() => prompt.IsFocused);
            var other = new Window { Width = 300, Height = 160, Position = new PixelPoint(40, 40), Title = "Focus guard verification" };
            other.Show();
            other.Activate();

            try
            {
                Until(() => other.IsActive && window.IsActive == false);
                Program.Pump((Task)Call(Property(project, "Browser"), "FocusGameAsync")!);
                Check(other.IsActive && window.IsActive == false,
                    "Game focus refuses to steal foreground activation from another window");
            }
            finally
            {
                other.Close();
                window.Activate();
                Until(() => window.IsActive);
            }

            VerifyGameInput(window, project, frame, "window reactivation");
        }

        internal static CoreWebView2Frame PrepareGameFrame(Window window, object project)
        {
            Program.Pump((Task)Call(window, "ActivateGameAsync", project)!, 30);
            var browser = Property(project, "Browser");
            Program.Pump((Task)Property(browser, "WhenInitialized"), 60);
            Until(() => (string)Field(browser, "_gameStartupPhase") == "ready");
            var core = ((CoreWebView2Controller)Field(browser, "_controller")).CoreWebView2;
            var previousSession = (string)Field(browser, "_gameStartupSession");
            CoreWebView2Frame? frame = null;
            EventHandler<CoreWebView2FrameCreatedEventArgs> created = (_, args) => frame = args.Frame;
            core.FrameCreated += created;

            try
            {
                core.Reload();
                Until(() =>
                {
                    var session = (string)Field(browser, "_gameStartupSession");

                    return frame != null && session.Length > 0 && session != previousSession
                        && (string)Field(browser, "_gameStartupPhase") == "ready"
                        && (bool)Field(browser, "_gameStartupPending") == false;
                });

                return frame
                    ?? throw new InvalidOperationException(
                        "The private game frame is unavailable.");
            }
            finally
            {
                core.FrameCreated -= created;
            }
        }

        private static string Page(object project, string agent)
            => ((Uri)Call(project, "AgentPage", agent, "https://agent-pages.invalid/start" + agent[^1])!).AbsoluteUri;

        private static void CheckRecovery(object providers, object browser)
        {
            const string thread = "https://agent-pages.invalid/thread/alpha?a=1&b=2#latest";
            var buttons = (IDictionary)Field(providers, "_buttons");
            var menu = ((Button)buttons["agent0"]!).ContextMenu!;
            var reload = menu.ItemsSource!.OfType<MenuItem>().Single(item => Equals(item.Header, "Reload page"));
            var errors = new List<string>();
            browser.GetType().GetEvent("FailedEvt")!.AddEventHandler(browser, (Action<string>)errors.Add);
            var old = (CoreWebView2Controller)Field(browser, "_controller");
            old.Close();
            Call(browser, "ResizeBrowser");
            Until(() => Field(browser, "_controller") != null);
            var replacement = Prepare(browser);
            Check(!ReferenceEquals(old, Field(browser, "_controller")) && errors.Count == 0
                && (string)Field(browser, "_pendingUrl") == thread,
                "A disconnected agent silently rebuilds its controller for the same thread");
            Navigate(replacement, thread);
            ((CoreWebView2Controller)Field(browser, "_controller")).Close();
            Call(browser, "ResizeBrowser");
            Program.Pump(Task.Delay(300));
            var recovery = (Control)Field(providers, "_recovery");
            Check(Field(browser, "_controller") == null && errors.Count == 0 && recovery.IsEffectivelyVisible,
                "Repeated disconnect offers local recovery without a global warning");
            ((Button)Field(recovery, "_reload")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var manual = Prepare(browser);
            Check(!recovery.IsVisible, "Reload clears the local failure");
            Check((string)Field(browser, "_pendingUrl") == thread, "Manual recovery retains the conversation");
            Navigate(manual, thread);
            reload.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check((string)Field(browser, "_pendingUrl") == "https://agent-pages.invalid/start0",
                "Healthy Reload page still opens the configured website");
        }

        private static CoreWebView2 Prepare(object browser)
        {
            Program.Pump((Task)Property(browser, "WhenInitialized"), 45);
            var core = ((CoreWebView2Controller)Field(browser, "_controller")).CoreWebView2;

            core.AddWebResourceRequestedFilter("https://agent-pages.invalid/*", CoreWebView2WebResourceContext.All);

            core.WebResourceRequested += (_, args) =>
            {
                var bytes = Encoding.UTF8.GetBytes("<!doctype html><title>Offline agent fixture</title><textarea></textarea>");
                args.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK", "Content-Type: text/html; charset=utf-8");
            };

            return core;
        }

        private static void Navigate(CoreWebView2 core, string url, bool success = true)
        {
            var completed = new TaskCompletionSource();
            ulong? navigationId = null;

            EventHandler<CoreWebView2NavigationStartingEventArgs> starting = (_, args) =>
            {
                if (args.Uri == url)
                    navigationId = args.NavigationId;
            };

            EventHandler<CoreWebView2NavigationCompletedEventArgs> handler = (_, args) =>
            {
                if (args.NavigationId != navigationId)
                    return;
                if (args.IsSuccess == success)
                    completed.TrySetResult();
                else
                    completed.TrySetException(new InvalidOperationException("Offline navigation failed: " + args.WebErrorStatus));
            };

            core.NavigationStarting += starting;
            core.NavigationCompleted += handler;

            try
            {
                // A new profile can still be starting its renderer. Keep the exact navigation ID and result checks.
                core.Navigate(url);
                Program.Pump(completed.Task, 60);
            }
            finally
            {
                core.NavigationCompleted -= handler;
                core.NavigationStarting -= starting;
            }
        }

        private static string ForegroundState(Window owner)
        {
            var foreground = GetForegroundWindow();
            GetWindowThreadProcessId(foreground, out var processId);
            var root = GetAncestor(foreground, 3);
            var ownerHandle = owner.TryGetPlatformHandle()?.Handle;
            var process = "none";
            if (processId != 0)
            {
                try
                {
                    using var foregroundProcess = Process.GetProcessById((int)processId);
                    process = foregroundProcess.ProcessName;
                }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    process = "unavailable";
                }
            }

            return $"process={process}; pid={processId}; ownProcess={processId == Environment.ProcessId}; ownRoot={root == ownerHandle}";
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window, uint flags);

        private static void Until(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(45);
            while (ready() == false)
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException(
                        "Agent-page fixture did not finish.");

                Program.Pump(Task.Delay(20));
            }
        }

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object Field(object owner, string name)
            => Program.Field(owner, name);

        private static void Set(object owner, string name, object value)
            => Program.Set(owner, name, value);

        private static object? Call(object owner, string name, params object[] args)
            => owner.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, args);

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
