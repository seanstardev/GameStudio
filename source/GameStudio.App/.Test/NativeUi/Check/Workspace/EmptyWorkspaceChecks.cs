using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class EmptyWorkspaceChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "empty-workspace-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));

            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            Call(settings, "SaveOpenGames", root, Array.Empty<string>(), null);
            Call(settings, "SaveTheme", "Ocean");
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));
            var agents = Array.CreateInstance(settings.GetType().Assembly.GetType("GameStudio.App.AgentDefinitionDto")!, 2);
            for (var index = 0; index < agents.Length; index++)
                agents.SetValue(Program.Create("AgentDefinitionDto", "agent" + index, "Agent " + index, "favicon",
                    "https://empty-workspace.invalid/", "Private fixture", false, "", Array.Empty<string>()), index);

            Call(catalog, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            var window = (Window)Program.Create("MainWindowView");
            window.Width = 1280;
            window.Height = 960;
            window.Position = new PixelPoint(-3000, 30);
            window.ShowActivated = false;
            var startupLeaked = false;

            window.LayoutUpdated += (_, _) =>
            {
                if ((bool)Program.Field(window, "_starting") && Program.Field(window, "_providers") is Control providers)
                    startupLeaked |= ((Control)Program.Field(providers, "_composer")).IsVisible;
            };

            window.Show();

            try
            {
                Program.Pump((Task)Program.Field(window, "_startupTask"), 90);
                var providers = (Control)Program.Field(window, "_providers");
                Check(startupLeaked == false, "Prompt controls never become visible during startup layout");
                VerifyEmpty("Initial empty workspace");
                var change = (Button)Program.Field(window, "_choose");
                var menu = window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "StudioMenu");
                Check(menu.IsEffectivelyVisible && !window.GetVisualDescendants().Contains(change),
                    "First run keeps Workspace inside the Studio menu");
                Save(window, "empty-workspace.png");
                Check(!((Button)Program.Field(window, "_cycleLayout")).IsEnabled, "Prompt layout is disabled without a composer");
                NativeHistoryChecks.CheckTemplateExplorer(window);
                Program.Pump(workspace.CreateAsync("Fixture", File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"))));
                Call(window, "TogglePanelDock");
                Check((bool)Program.Field(window, "_panelsDocked") == false, "An empty workspace cannot dock its panels");

                var creating = (Task)Call(window, "HandleNativeGameActionAsync", "new", "")!;
                var creationDialog = WaitForDialog();
                Check(creationDialog.IsVisible, "New game opens directly from a workspace without a placeholder session");
                Call(creationDialog, "Complete");
                Program.Pump(creating, 90);
                VerifyEmpty("After cancelling New game");
                var opening = (Task)Call(window, "HandleNativeGameActionAsync", "open", "")!;
                var chooser = WaitForDialog();
                chooser.GetVisualDescendants().OfType<Button>().Single(item => item.GetType().Name == "OpenGameItemView")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(opening, 90);
                var project = Program.Field(window, "_activeProject");
                var buttons = ((IDictionary)Program.Field(providers, "_buttons")).Values.Cast<Button>().ToArray();
                Check(((Control)Program.Field(window, "_workspaceSurface")).IsVisible && ((Control)Program.Field(providers, "_composer")).IsVisible
                    && ((Control)Property(project, "Panels")).IsVisible, "Opening a game restores prompt, Activities and History controls");
                Check(buttons.Length == agents.Length && buttons.All(button => button.IsEnabled && button.Focusable && button.ContextMenu != null),
                    "Opening a game restores normal agent selection and context menus");
                var gameBrowser = Property(project, "Browser");
                Call(providers, "RestoreSelection", "agent1");
                var flyout = (Flyout)menu.Flyout!;
                flyout.ShowAt(menu);
                Program.Pump(Task.Delay(180));
                var controls = (StackPanel)flyout.Content!;
                var presenter = controls.GetVisualAncestors().OfType<FlyoutPresenter>().Single();
                Check(Equals(presenter.Background, controls.FindResource(controls.ActualThemeVariant, "ToolTipBackground"))
                    && Equals(presenter.BorderBrush, controls.FindResource(controls.ActualThemeVariant, "ToolTipBorderBrush"))
                    && Equals(presenter.Foreground, controls.FindResource(controls.ActualThemeVariant, "ToolTipForeground")),
                    "Studio menu uses the agent tooltip palette in Ocean");

                var workspaceItem = controls.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == "StudioMenuWorkspace");

                var theme = (ComboBox)Program.Field(window, "_theme");
                var cycle = (Button)Program.Field(window, "_cycleLayout");
                Check(workspaceItem.IsEffectivelyVisible && ReferenceEquals(workspaceItem, change)
                    && theme.IsEffectivelyVisible && cycle.IsEffectivelyVisible && cycle.IsEnabled,
                    "Menu exposes guarded workspace switching, theme and prompt layout");
                var previous = Program.Field(window, "_promptLayout");
                cycle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!previous.Equals(Program.Field(window, "_promptLayout")), "Prompt layout cycles from the menu");
                theme.IsDropDownOpen = true;
                Program.Pump(Task.Delay(100));
                Check(flyout.IsOpen && theme.IsDropDownOpen, "Theme dropdown stays open over the menu");
                theme.IsDropDownOpen = false;
                flyout.Hide();
                var agentBrowser = Property(providers, "ActiveBrowser");
                Program.Pump((Task)Property(agentBrowser, "WhenInitialized"), 40);
                Check(((Button)Program.Field(Property(project, "Panels"), "_dock")).IsEnabled,
                    "An active game enables its docking control");
                Program.Pump(Task.Delay(500));
                var panels = (Control)Property(project, "Panels");
                bool Collapsed()
                    => (bool)Property(panels, "IsCollapsed");

                Check(Collapsed(), "An empty game opens with the headings visible and the panel body collapsed");
                var activities = Property(project, "Activities");
                Call(activities, "Begin", "auto-expand", "Fixture", "Fixture", "First request");
                Check(!Collapsed(), "First activity expands the empty panel");
                Call(activities, "Reset");
                Check(!Collapsed(), "Removing the last activity preserves game size");
                ((Button)Program.Field(panels, "_collapse")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Call(activities, "Begin", "manual-collapse", "Fixture", "Fixture", "Second request");
                Check(Collapsed(), "New activity respects explicit collapse");
                Call(activities, "Reset");
                panels.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == "ProjectPanel-History")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!Collapsed(), "Selecting a tab restores the panel body");

                Call(window, "SetGameFullscreen", true);
                Call(window, "UpdatePostControls");
                Check(((Control)Property(project, "Panels")).IsVisible == false, "Control refresh keeps game-fullscreen panels hidden");
                Call(window, "SetGameFullscreen", false);
                Check(((Control)Property(project, "Panels")).IsVisible
                    && ((Button)Program.Field(Property(project, "Panels"), "_dock")).IsEnabled, "Leaving game fullscreen restores available panels");
                Call(window, "SetAgentFullscreen", true);
                Call(window, "UpdatePostControls");
                Check(((Control)Program.Field(providers, "_composer")).IsVisible == false, "Control refresh keeps agent-fullscreen prompt controls hidden");
                Call(window, "SetAgentFullscreen", false);
                Check(((Control)Program.Field(providers, "_composer")).IsVisible && ((Control)Property(project, "Panels")).IsVisible,
                    "Leaving agent fullscreen restores prompt and panel controls");
                Call(window, "TogglePanelDock");
                Check((bool)Program.Field(window, "_panelsDocked"), "A real game can still dock its panels");
                var agentPages = ((IDictionary)Property(project, "AgentBrowsers")).Values.Cast<object>().ToArray();
                Check(agentPages.Length == 2, "The resource check covers active and inactive agent pages");
                Program.Pump((Task)Call(window, "RemoveGameAsync", project)!, 90);
                Check(Program.Field(gameBrowser, "_controller") == null && agentPages.All(page => Program.Field(page, "_controller") == null),
                    "Closing the last game releases its game and agent WebView controllers");
                Program.Pump((Task)Call(window, "OpenGameAsync", (object?)null)!, 90);
                Check((bool)Program.Field(window, "_panelsDocked") == false, "Closing the last game restores horizontal panel layout");
                VerifyEmpty("After closing the last game");
                Save(window, "empty-after-docked-game.png");
                Program.Pump((Task)Call(window, "OpenGameAsync", "Fixture")!, 90);
                project = Program.Field(window, "_activeProject");
                Check(((Control)Program.Field(providers, "_composer")).IsVisible && ((Control)Property(project, "Panels")).IsVisible
                    && (bool)Program.Field(window, "_panelsDocked") == false, "Reopening restores controls in horizontal mode");
                Save(window, "empty-reopened-game.png");
                Close(window);
                var restored = (Window)Program.Create("MainWindowView");
                restored.Position = new PixelPoint(-3000, 30);
                restored.ShowActivated = false;
                var restoreLeaked = false;

                restored.LayoutUpdated += (_, _) =>
                {
                    if ((bool)Program.Field(restored, "_starting") && Program.Field(restored, "_providers") is Control tabs)
                    {
                        restoreLeaked |= ((Control)Program.Field(tabs, "_composer")).IsVisible;
                        foreach (var item in ((IEnumerable)Program.Field(restored, "_projects")).Cast<object>())
                            restoreLeaked |= ((Control)Property(item, "Panels")).IsVisible;
                    }
                };

                restored.Show();

                try
                {
                    Program.Pump((Task)Program.Field(restored, "_startupTask"), 90);
                    Check(restoreLeaked == false, "Remembered-game startup never renders prompt or Activities/History controls early");
                    Check((string)Property(Program.Field(restored, "_activeProject"), "Name") == "Fixture"
                        && ((Control)Program.Field(Program.Field(restored, "_providers"), "_composer")).IsVisible,
                        "Remembered-game startup restores normal controls when ready");
                    var bar = Program.Field(restored, "_postingBar");
                    var picker = Property(bar, "SnapshotPicker");
                    var snap = (Button)Program.Field(picker, "_capture");
                    for (var attempt = 0; attempt < 600 && !snap.IsEffectivelyEnabled; attempt++)
                        Program.Pump(Task.Delay(50));
                    Check(snap.IsEffectivelyEnabled, "Snap becomes available on restored startup without editing the prompt");
                    var active = Program.Field(restored, "_activeProject");
                    Program.Pump((Task)Call(restored, "PostSnapshotAsync", Property(active, "Id"), null)!, 40);
                    Check(string.IsNullOrWhiteSpace(((TextBox)Program.Field(restored, "_prompt")).Text)
                        && ((Button)Program.Field(bar, "_plainPrompt")).IsEffectivelyEnabled,
                        "A snap alone enables Ask an agent");
                }
                finally
                {
                    Close(restored);
                }

                void VerifyEmpty(string phase)
                {
                    Check(((Button)Program.Field(window, "_choose")).IsEnabled && ((ComboBox)Program.Field(window, "_theme")).IsEnabled
                        && ((Control)Program.Field(window, "_gameTabs")).GetType().GetProperty("Actions")!.GetValue(Program.Field(window, "_gameTabs")) is Control actions
                        && actions.GetVisualDescendants().OfType<Button>().All(button => button.IsEnabled == false)
                        && ((Button)Program.Field(window, "_applicationFullscreenButton")).IsEnabled,
                        phase + ": Workspace, theme and fullscreen remain usable; duplicate New/Open actions are disabled");
                    Check(((Control)Program.Field(window, "_workspaceSurface")).IsVisible == false
                        && ((Control)Program.Field(window, "_toolbarFrame")).IsVisible
                        && ((Control)Program.Field(window, "_landing")).IsVisible,
                        phase + ": landing and the top bar are rendered, with the game workspace hidden");
                    Check(((Control)Program.Field(window, "_gameArea")).IsVisible == false,
                        phase + ": the entire right-hand game container is hidden");
                    Check(((Control)Program.Field(window, "_browserDivider")).IsVisible == false,
                        phase + ": the inactive game-area splitter is hidden");
                    Check(((Control)Program.Field(window, "_gameTabs")).IsVisible == false,
                        phase + ": the empty game-tab strip is not rendered");
                    Check(((TextBlock)Program.Field(providers, "_emptyPage")).Text == "", phase + ": the left-hand empty hint is absent");
                    Check(((Control)Program.Field(providers, "_composer")).IsVisible == false
                        && ((Control)Program.Field(providers, "_promptDivider")).IsVisible == false && ((Grid)providers).RowDefinitions[3].MaxHeight == 0,
                        phase + ": prompt area and its reserved space are collapsed");
                    Check(((IDictionary)Program.Field(providers, "_buttons")).Count == 0
                        && ((IList)Program.Field(providers, "_favicons")).Count == 0
                        && ((Avalonia.Threading.DispatcherTimer)Program.Field(providers, "_wakeTimer")).IsEnabled == false,
                        phase + ": no agent artwork retries or wake timer run behind the hidden workspace");
                    Check(((IEnumerable)Program.Field(window, "_projects")).Cast<object>().Any() == false
                        && Property(providers, "ActiveBrowser") == null
                        && ((IEnumerable)Program.Field(providers, "_projectSessions")).Cast<object>().Any() == false,
                        phase + ": there is no placeholder project or background game/agent page");
                    foreach (var item in ((IEnumerable)Program.Field(window, "_projects")).Cast<object>())
                    {
                        Check(((Control)Property(item, "Panels")).IsVisible == false && ((Control)Property(item, "Divider")).IsVisible == false
                            && ((Button)Program.Field(Property(item, "Panels"), "_dock")).IsEnabled == false,
                            phase + ": Activities, History, splitter and docking control are unavailable");
                    }

                }

                Window WaitForDialog()
                {
                    for (var attempt = 0; attempt < 500; attempt++)
                    {
                        var dialog = window.OwnedWindows.FirstOrDefault(item => item.GetType().Name == "GameDialogView" && item.IsVisible);
                        if (dialog != null)
                            return dialog;
                        Program.Pump(Task.Delay(20));
                    }

                    throw new InvalidOperationException("The workspace action did not open its dialog.");
                }
            }
            finally
            {
                Close(window);
                FixtureFolders.Delete(root);
            }
        }

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static void Close(Window window)
        {
            if ((bool)Program.Field(window, "_closeReady"))
                return;

            window.Close();
            for (var attempt = 0; attempt < 1000 && (bool)Program.Field(window, "_closeReady") == false; attempt++)
                Program.Pump(Task.Delay(20));
            Check((bool)Program.Field(window, "_closeReady"), "The empty-workspace fixture drains its normal owners");
        }

        private static object? Call(object owner, string name, params object?[] args)
            => owner.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, args);

        private static byte[] Capture(Control control)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(control.Bounds.Width), (int)Math.Ceiling(control.Bounds.Height)));
            image.Render(control);
            using var output = new MemoryStream();
            image.Save(output);

            return output.ToArray();
        }

        private static void Save(Window window, string name)
            => File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, name), Capture(window));

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
