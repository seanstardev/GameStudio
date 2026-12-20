using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class StagedUpdateChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "ready-update-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var template = File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"));
            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));
            Program.Pump(workspace.CreateAsync("Fixture", template));
            Program.Pump(workspace.CreateAsync("Second", template));
            var game = Path.Combine(root, "Workspace", "games", "Fixture");
            var patch = "*** Begin Patch\n*** Add File: agents_docs/approved.md\n+Explicitly approved update\n*** End Patch\nGAMESTUDIO_DIFF_SUMMARY: Add approval notes\n";
            var pending = new PendingUpdateDto("native-ready", "diff-native-ready", patch, "Offline agent", "Create a note");
            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            Call(settings, "SaveOpenGames", root, new[] { "Fixture", "Second" }, "Second");
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));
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
                Check((string)Property(Program.Field(window, "_activeProject"), "Name") == "Second", "Game startup never switches away from the selected game");
                var projects = ((IEnumerable)Program.Field(window, "_projects")).Cast<object>();
                var target = projects.Single(project => (string)Property(project, "Name") == "Fixture");
                void Discover(PendingUpdateDto update, params string[] candidates)
                {
                    var packet = Program.Create("ProjectPacketDto", Array.Empty<string>(), "", "", update.Binding, "Fixture");
                    packet.GetType().GetProperty("ActivityId")!.SetValue(packet, update.Id);
                    Program.Pump((Task)Call(window, "OfferDiscoveryAsync", target, Property(target, "Browser"), agent,
                        packet, candidates, (Func<bool>)(() => true), System.Threading.CancellationToken.None)!);
                }

                Discover(pending, "broken patch");
                Check(((IDictionary)Program.Field(window, "_imports")).Count == 0, "Idle invalid patch creates no import");
                Discover(pending, "broken patch", patch, patch.Replace("approved.md", "alternative.md"), "bad reply");
                Wait(() => (bool)Property(target, "Unread"), "New discovery attracts attention");
                Check((bool)Property(target, "Unread"), "Another game's ready update keeps its NEW attention");
                var targetModel = Property(target, "Activities");
                for (var index = 0; index < 6; index++)
                    Call(targetModel, "Begin", "navigation-" + index, "Fixture", "Fixture", "Later waiting activity");
                var targetPanels = Property(target, "Panels");
                SelectHistory(targetPanels);
                Check(Program.Field(targetPanels, "_selected").ToString() == "History", "Inactive ready game starts on History for the navigation regression");
                Click(window, "GameTab-" + Property(target, "Id"));
                Wait(() => ReferenceEquals(Program.Field(window, "_activeProject"), target), "The user selects the ready update's game");
                Wait(() => window.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "ActivityApplyUpdate"), "Discovery shows the ready card without applying");
                Check(Program.Field(targetPanels, "_selected").ToString() == "Activities", "Selecting a NEW game immediately opens Activities");
                var targetPane = Property(target, "ActivityPane");
                var page = Property(targetPane, "Page");
                var viewer = (ScrollViewer)Property(Property(page, "Scroller"), "Viewer");
                Wait(() => viewer.Offset.X > 0, "Navigation scrolls to the ready card rather than the newer waiting cards");
                var canceled = Enum.Parse(targetModel.GetType().Assembly.GetType("GameStudio.App.DiffImportPhaseEnum")!, "Canceled");
                using ((IDisposable)Call(targetModel, "DeferNotifications")!)
                {
                    for (var index = 0; index < 6; index++)
                    {
                        Call(targetModel, "SetState", "navigation-" + index, canceled, "Fixture finished");
                        Call(targetModel, "Dismiss", "navigation-" + index);
                    }
                }
                var project = Program.Field(window, "_activeProject");
                using var modeChecks = new GameModeChecks(Property(project, "Browser"));
                var files = Property(project, "Files");
                var engine = Property(files, "Engine");
                var session = (ProjectSession)Property(engine, "Session");
                var before = File.ReadAllBytes(Path.Combine(game, "game.html"));
                var history = session.ReadHistoryAsync();
                Program.Pump(history);
                Check(history.Result.Count == 0, "Discovery creates no history entry");
                var imports = (IDictionary)Program.Field(window, "_imports");
                var import = imports["native-ready"]!;
                Check((bool)Property(import, "IsListening") == false, "Discovered ready card does not start browser listening");
                Check((string)Property(Property(import, "Pending"), "Body") == patch,
                    "First valid candidate wins even when more valid and invalid responses follow");
                var taskbar = Program.Field(window, "_taskbarAttention");
                Check(window.IsActive || (bool)Property(taskbar, "IsFlashing"), "Unfocused ready update requests taskbar attention");
                Call(taskbar, "Stop");
                Check((bool)Property(taskbar, "IsFlashing") == false, "Taskbar attention can be stopped without changing the update");
                VerifyFaultAttention(window, target, projects.Single(item => (string)Property(item, "Name") == "Second"));
                VerifyPanelResults(window, target);
                var card = window.GetVisualDescendants().OfType<Control>().Single(control => control.GetType().Name == "ActivityCardView");
                Check(card.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "NEW"), "Ready card uses the shared uppercase NEW label");
                Check(card.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "1 file · 1 change"),
                    "Ready card shows validated file and change counts");
                Check((string)Property(Property(Property(card, "Snapshot"), "Preview"), "Description") == "Add approval notes",
                    "Ready card receives the update summary");
                var timer = Program.Field(card, "_attention");
                Check((TimeSpan)Property(timer, "Interval") == TimeSpan.FromMilliseconds(900), "Ready card shares the game-tab pulse timing");
                using (var render = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height)))
                {
                    render.Render(window);
                    render.Save(Path.Combine(AppContext.BaseDirectory, "ready-update.png"));
                }

                var cancel = Action(window, project, "native-ready", "Cancel");
                Wait(() => window.OwnedWindows.Any(dialog => AutomationProperties.GetAutomationId(dialog) == "PendingUpdateDiscardDialog"), "Discard opens a confirmation");
                var dialog = window.OwnedWindows.Single(item => AutomationProperties.GetAutomationId(item) == "PendingUpdateDiscardDialog");
                OverlayLoadingChecks.WaitReady(dialog);
                Check(Button(dialog, "PendingUpdateDiscardNo").IsDefault, "No is the default discard answer");
                Click(dialog, "PendingUpdateDiscardNo");
                Program.Pump(cancel);
                Check(imports.Contains("native-ready"), "No preserves the ready update");
                Check(before.SequenceEqual(File.ReadAllBytes(Path.Combine(game, "game.html"))), "No leaves the current game untouched");

                cancel = Action(window, project, "native-ready", "Cancel");
                Wait(() => window.OwnedWindows.Any(item => AutomationProperties.GetAutomationId(item) == "PendingUpdateDiscardDialog"), "Discard can be requested again");
                dialog = window.OwnedWindows.Single(item => AutomationProperties.GetAutomationId(item) == "PendingUpdateDiscardDialog");
                OverlayLoadingChecks.WaitReady(dialog);
                Click(dialog, "PendingUpdateDiscardYes");
                Program.Pump(cancel);
                Check(imports.Contains("native-ready") == false && File.Exists(Path.Combine(game, "state/pending", "native-ready.xml")) == false, "Yes removes the card and leaves no pending record");
                Check(before.SequenceEqual(File.ReadAllBytes(Path.Combine(game, "game.html"))), "Discard leaves game and applied history untouched");

                var alternative = patch.Replace("Explicitly approved update", "Second alternative");
                var next = new PendingUpdateDto("native-apply", pending.Binding, alternative, "Offline agent", "Create a note");
                Discover(next, patch, alternative);
                Wait(() => window.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "ActivityApplyUpdate"), "Second ready update is shown");
                Check((string)Property(Property(imports[next.Id]!, "Pending"), "Body") == alternative,
                    "Discard suppresses the first alternative for this session");
                var browser = Property(project, "Browser");
                Program.Pump((Task)Property(browser, "WhenInitialized"), 60);
                Wait(() => (bool)Program.Field(browser, "_gameStartupPending") == false, "Hosted game is ready for application", 60);
                window.Activate();
                Wait(() => window.IsActive, "Apply fixture has foreground input focus");
                var controller = (CoreWebView2Controller)Program.Field(browser, "_controller");
                window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "ActivityApplyUpdate").Focus();
                Click(window, "ActivityApplyUpdate");
                Wait(() => imports.Contains("native-apply") == false, "Explicit Apply completes and removes the activity", 60);
                Wait(() =>
                {
                    var focused = controller.CoreWebView2.ExecuteScriptAsync("document.hasFocus() && document.activeElement?.id === 'gameFrame'");
                    Program.Pump(focused);

                    return focused.Result == "true";
                }, "Successful Apply transfers native keyboard focus into index.html's game iframe", 60);
                Check(Program.Field(browser, "_applyFocusSession") == null, "Apply focus handoff is consumed once for the reloaded session");
                history = session.ReadHistoryAsync();
                Program.Pump(history);
                Check(history.Result.Count == 1 && before.SequenceEqual(File.ReadAllBytes(Path.Combine(game, "game.html"))) == false, "Apply makes exactly one native game/history commit");
                Check(File.Exists(Path.Combine(game, "state/pending", "native-apply.xml")) == false, "Apply writes no pending record");
                modeChecks.CheckNoWarnings("Applying a staged update");
                var panels = Property(project, "Panels");
                // History refresh is asynchronous and can finish after iframe focus is restored.
                Wait(() => Program.Field(panels, "_selected").ToString() == "History" && (bool)Property(Program.Field(Program.Field(panels, "_activityHeader"), "_attention"), "IsEnabled") == false,
                    "Successful Apply selects History without flashing Activities");
                var clear = (Button)Program.Field(Property(project, "ActivityPane"), "_cancelAll");
                Check(clear.Content is StackPanel clearLabel && clearLabel.Children.First() is Viewbox,
                    "Cancel all includes the shared X vector");

                var waitingBody = patch.Replace("approved.md", "pending.md", StringComparison.Ordinal);
                var waiting = new PendingUpdateDto("native-restart", "diff-native-restart", waitingBody, "Offline agent", "Another update");
                Discover(waiting, alternative, waitingBody);
                Wait(() => ((IEnumerable)Call(Property(project, "Activities"), "Snapshot")!).Cast<object>()
                    .Any(item => (string)Property(item, "DiffId") == waiting.Id && (string)Property(item, "Phase") == "ready"),
                    "The received update reaches Ready before closing");
                history = session.ReadHistoryAsync();
                Program.Pump(history);
                Check(history.Result.Count == 1, "Staging another pending update never commits");
                window.Close();
                Wait(() => window.OwnedWindows.Any(dialog => AutomationProperties.GetAutomationId(dialog) == "ApplicationCloseDialog"), "Closing with a ready update retains the pending-work warning");
                var closing = window.OwnedWindows.Single(dialog => AutomationProperties.GetAutomationId(dialog) == "ApplicationCloseDialog");
                closing.GetVisualDescendants().OfType<Button>().Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == "Close app").RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                Wait(() => (bool)Program.Field(window, "_closeReady"), "Closing drains ready work without applying it", 60);
                Check(!File.Exists(Path.Combine(game, "state/pending", waiting.Id + ".xml")), "Closing never saves the ready patch");
            }
            finally
            {
                if ((bool)Program.Field(window, "_closeReady") == false)
                {
                    window.Close();
                    Wait(() => (bool)Program.Field(window, "_closeReady") || window.OwnedWindows.Any(dialog =>
                        AutomationProperties.GetAutomationId(dialog) == "ApplicationCloseDialog"), "Fixture starts closing");
                    if ((bool)Program.Field(window, "_closeReady") == false)
                    {
                        var confirmation = window.OwnedWindows.Single(dialog => AutomationProperties.GetAutomationId(dialog) == "ApplicationCloseDialog");
                        confirmation.GetVisualDescendants().OfType<Button>().Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == "Close app")
                            .RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                        Wait(() => (bool)Program.Field(window, "_closeReady"), "Private fixture drains and closes", 60);
                    }
                }
                FixtureFolders.Delete(root);
            }
        }

        private static void VerifyFaultAttention(Window window, object project, object other)
        {
            var model = Property(project, "Activities");
            var panels = Property(project, "Panels");
            var taskbar = Program.Field(window, "_taskbarAttention");
            var phase = model.GetType().Assembly.GetType("GameStudio.App.DiffImportPhaseEnum")!;
            Call(model, "Begin", "fault-navigation", "Offline", "Fixture", "Rejected update");
            SelectHistory(panels);
            Program.Pump((Task)Call(window, "ActivateGameAsync", other)!, 30);
            Call(taskbar, "Stop");
            Call(model, "SetState", "fault-navigation", Enum.Parse(phase, "Rejected"), "Patch rejected: source mismatch");

            Check(ReferenceEquals(Program.Field(window, "_activeProject"), other), "A background fault never switches games");
            Check((string)Property(project, "UnreadFaultId") == "fault-navigation" && (bool)Property(project, "Unread") == false,
                "A rejected patch requests Fault attention rather than NEW");
            Check(window.IsActive || (bool)Property(taskbar, "IsFlashing"), "A new fault flashes the taskbar while Studio is unfocused");
            window.UpdateLayout();
            Program.Pump(Task.Delay(50));
            var tab = Button(window, "GameTab-" + Property(project, "Id"));
            var header = tab.GetVisualAncestors().OfType<Border>().Single(item => item.GetType().Name == "StudioTabHeaderView");
            Check(tab.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Fault")
                && tab.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "NEW") == false,
                "The game tab shows the title-case Fault badge");
            Check((bool)Program.Field(header, "_fault") && ((ISolidColorBrush)header.BorderBrush!).Color == Color.Parse("#F2C66D"),
                "The fault tab uses the amber outline");
            var timer = (Avalonia.Threading.DispatcherTimer)Program.Field(header, "_attention");
            // The offscreen fixture can be inactive while another window owns focus.
            header.GetType().GetMethod("SetActive")!.Invoke(header, new object[] { true });
            Check(timer.IsEnabled && timer.Interval == TimeSpan.FromMilliseconds(900), "Fault attention reuses the shared pulse timing");
            header.GetType().GetMethod("SetActive")!.Invoke(header, new object[] { false });
            Check(timer.IsEnabled == false, "Hiding a fault tab stops its timer");
            header.GetType().GetMethod("SetActive")!.Invoke(header, new object[] { true });
            Check(timer.IsEnabled && (bool)Program.Field(header, "_fault"), "Resuming attention retains the amber fault palette");
            using (var render = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height)))
            {
                render.Render(window);
                render.Save(Path.Combine(AppContext.BaseDirectory, "fault-tab.png"));
            }

            Click(window, "GameTab-" + Property(project, "Id"));
            Wait(() => ReferenceEquals(Program.Field(window, "_activeProject"), project), "The user selects the faulted game");
            Check(project.GetType().GetProperty("UnreadFaultId")!.GetValue(project) == null
                && Program.Field(panels, "_selected").ToString() == "Activities",
                "Visiting the fault tab clears attention and opens Activities");
            Call(model, "SetState", "fault-navigation", Enum.Parse(phase, "Canceled"), "Cancelled fixture");
            Call(model, "Dismiss", "fault-navigation");

            Program.Pump((Task)Call(window, "ActivateGameAsync", other)!, 30);
            Call(model, "Begin", "terminal-fault", "Offline", "Fixture", "Terminal failure");
            Call(taskbar, "Stop");
            Call(model, "SetState", "terminal-fault", Enum.Parse(phase, "Failed"), "Reader failed");
            Check((string)Property(project, "UnreadFaultId") == "terminal-fault" && (bool)Property(project, "Unread") == false,
                "Terminal acquisition failures also use Fault without publishing NEW");
            Check(window.IsActive || (bool)Property(taskbar, "IsFlashing"), "Terminal faults request unfocused taskbar attention");
            Call(model, "Dismiss", "terminal-fault");
            Check(project.GetType().GetProperty("UnreadFaultId")!.GetValue(project) == null,
                "Removing an unseen fault clears stale tab attention");
            Call(model, "Begin", "resource-fault", "Offline", "Fixture", "Collect an image");
            Call(taskbar, "Stop");
            Call(model, "SetResourceState", "resource-fault", "resource-error", "Resource download failed");
            Check((string)Property(project, "UnreadFaultId") == "resource-fault",
                "Resource errors use the same other-game fault attention");
            Check(window.IsActive || (bool)Property(taskbar, "IsFlashing"), "Resource errors request unfocused taskbar attention");
            Call(model, "SetResourceState", "resource-fault", "canceled", "Fixture finished");
            Call(model, "Dismiss", "resource-fault");
            Call(taskbar, "Stop");
            Check((bool)Property(taskbar, "IsFlashing") == false && project.GetType().GetProperty("UnreadFaultId")!.GetValue(project) == null,
                "Cancellation cleanup does not request fresh fault attention");
            Program.Pump((Task)Call(window, "ActivateGameAsync", project)!, 30);
            Call(model, "Begin", "foreground-game-fault", "Offline", "Fixture", "Active game fault");
            Call(model, "SetState", "foreground-game-fault", Enum.Parse(phase, "Failed"), "Active game failure");
            Check(project.GetType().GetProperty("UnreadFaultId")!.GetValue(project) == null,
                "A fault in the selected game does not mark its tab unread");
            Check(window.IsActive || (bool)Property(taskbar, "IsFlashing"), "An active game's fault still requests attention when Studio is unfocused");
            Call(model, "Dismiss", "foreground-game-fault");
            Call(taskbar, "Stop");
        }

        private static void VerifyPanelResults(Window window, object project)
        {
            var model = Property(project, "Activities");
            var panels = Property(project, "Panels");
            var header = Program.Field(panels, "_activityHeader");
            var timer = (Avalonia.Threading.DispatcherTimer)Program.Field(header, "_attention");
            var page = Property(Property(project, "ActivityPane"), "Page");
            var viewer = (ScrollViewer)Property(Property(page, "Scroller"), "Viewer");
            var phase = model.GetType().Assembly.GetType("GameStudio.App.DiffImportPhaseEnum")!;
            Call(model, "Begin", "panel-result", "Offline", "Fixture", "An older activity receives a result");
            for (var index = 0; index < 6; index++)
                Call(model, "Begin", "panel-later-" + index, "Offline", "Fixture", "Newer waiting activity");
            SelectHistory(panels);
            Call(model, "SetState", "panel-result", Enum.Parse(phase, "Ready"), "Ready to apply");

            Check(Program.Field(panels, "_selected").ToString() == "Activities", "A ready result immediately selects Activities in the active game");
            Wait(() => viewer.Offset.X > 0, "Ready arrival reveals its exact older card rather than the newest waiting activity");
            Check(timer.IsEnabled == false,
                "The Activities heading stays steady after automatically revealing a ready card");
            var pane = (Control)Property(project, "ActivityPane");
            pane.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
            Check(timer.IsEnabled == false, "Pane interaction never starts Activities heading flashing");
            Click((Control)panels, "ProjectPanel-Activities");
            Check(timer.IsEnabled == false, "Clicking Activities acknowledges its heading attention");
            viewer.Offset = default;
            SelectHistory(panels);
            Call(model, "SetState", "panel-result", Enum.Parse(phase, "Rejected"), "Patch rejected: correction needed");

            Check(Program.Field(panels, "_selected").ToString() == "Activities", "A new fault immediately selects Activities in the active game");
            Wait(() => viewer.Offset.X > 0, "A fault reveals the exact affected card even when newer waiting cards exist");
            Check(timer.IsEnabled == false, "A new fault never flashes the Activities heading");
            using (var render = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height)))
            {
                render.Render(window);
                render.Save(Path.Combine(AppContext.BaseDirectory, "activities-fault.png"));
            }

            var faultBody = pane.GetVisualDescendants().OfType<Button>().Single(button =>
                AutomationProperties.GetAutomationId(button) == "ActivityFailureDetailsBody");

            var pointer = new Avalonia.Input.Pointer(1, PointerType.Mouse, true);
            var pressed = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            faultBody.RaiseEvent(new PointerPressedEventArgs(faultBody, pointer, window, new Point(4, 4), 0, pressed, KeyModifiers.None, 1));
            pointer.Capture(null);
            Check(timer.IsEnabled == false && Program.Field(panels, "_attentionTarget") == null,
                "Clicking a fault card acknowledges amber heading attention without removing the fault");
            Call(panels, "SynchronizeAttention", Call(model, "Snapshot")!);
            Call(panels, "SetActive", false);
            Call(panels, "SetActive", true);
            Check(timer.IsEnabled == false, "An acknowledged fault stays acknowledged through refresh and game activation");
            Call(model, "SetState", "panel-result", Enum.Parse(phase, "Rejected"), "A genuinely new fault");
            Check(timer.IsEnabled == false, "Another new fault preserves a steady Activities heading");
            pane.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space, Handled = true });
            Check(timer.IsEnabled == false, "Keyboard interaction acknowledges a fault even when the child consumes the key");

            var retained = ((IEnumerable)Call(model, "Snapshot")!).Cast<object>().Single(item => (string)Property(item, "DiffId") == "panel-result");
            Check((string)Property(retained, "Phase") == "rejected"
                && ((IEnumerable)Property(retained, "Failures")).Cast<object>().Count() == 2,
                "Acknowledgement preserves the listening phase and recorded faults");

            SelectHistory(panels);
            Call(panels, "OverlayChanged", window, true);
            Call(model, "SetState", "panel-result", Enum.Parse(phase, "Rejected"), "Another new fault while a dialog is open");
            Check(Program.Field(panels, "_selected").ToString() == "History", "An open overlay defers the result navigation");
            Call(panels, "OverlayChanged", window, false);
            Wait(() => Program.Field(panels, "_selected").ToString() == "Activities", "Closing the overlay reveals the waiting fault");
            Check(timer.IsEnabled == false, "Deferred navigation keeps Activities heading steady");
            Call(model, "SetState", "panel-result", Enum.Parse(phase, "Processing"), "Checking correction");
            Check(timer.IsEnabled == false, "Resolving the fault clears stale heading attention");
            SelectHistory(panels);
            Call(model, "SetState", "panel-result", Enum.Parse(phase, "Ready"), "Corrected update ready");
            Check(timer.IsEnabled == false, "A corrected ready result does not flash its heading");
            using ((IDisposable)Call(model, "DeferNotifications")!)
            {
                foreach (var id in Enumerable.Range(0, 6).Select(index => "panel-later-" + index).Append("panel-result"))
                {
                    Call(model, "SetState", id, Enum.Parse(phase, "Canceled"), "Fixture finished");
                    Call(model, "Dismiss", id);
                }
            }
            Check(timer.IsEnabled == false, "Removing the result clears its pulse without affecting another ready activity");
        }

        private static Task Action(Window window, object project, string id, string action)
        {
            var value = Enum.Parse(Assembly.Load("GameStudio.App").GetType("GameStudio.App.ActivityActionEnum")!, action);
            var command = Program.Create("ActivityActionRequestDto", Property(project, "Id"), id, value, null!);

            return (Task)Call(window, "HandleActivityActionAsync", command)!;
        }

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;
        private static void SelectHistory(object panels)
        {
            var page = Program.Field(panels, "_selected").GetType();
            Call(panels, "Select", Enum.Parse(page, "History"), false);
        }

        private static object? Call(object owner, string method, params object[] arguments)
            => owner.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(owner, arguments);
        private static Button Button(Control owner, string id)
            => owner.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == id);
        private static void Click(Control owner, string id)
            => Button(owner, id).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));

        private static void Wait(Func<bool> condition, string message, int seconds = 30)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (condition() == false && DateTime.UtcNow < until)
                Program.Pump(Task.Delay(30));

            Check(condition(), message);
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
