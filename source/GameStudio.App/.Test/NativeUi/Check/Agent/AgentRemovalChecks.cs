using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class AgentRemovalChecks
    {
        public static void Run(int confirmationRounds = 1)
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "remove-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            var first = Agent("alpha");
            var agents = Array.CreateInstance(first.GetType(), 2);
            agents.SetValue(first, 0);
            agents.SetValue(Agent("bravo"), 1);
            var catalog = Program.Create("AgentCatalogDto", agents, Array.Empty<string>());
            var store = Program.Create("AgentCatalogStore", Path.Combine(folder, "Workspace"));
            store.GetType().GetMethod("Save")!.Invoke(store, new[] { catalog });
            var settings = Program.Create("AppSettings", Path.Combine(folder, "Workspace"));
            settings.GetType().GetMethod("SaveAgentAvailability")!.Invoke(settings, new object[] { "alpha", DateTimeOffset.UtcNow.AddHours(1) });
            var providers = (Control)Program.Create("AiBrowserTabsView", new Border(), store, settings);
            providers.GetType().GetMethod("RestoreSelection")!.Invoke(providers, new object[] { "bravo" });
            providers.GetType().GetMethod("RestoreSelection")!.Invoke(providers, new object[] { "alpha" });
            var browsers = (IDictionary)Program.Field(providers, "_browsers");
            var retainedBravo = browsers["bravo"];
            ((Panel)Program.Field(providers, "_pages")).Children.Clear();
            var owner = new Window { Content = providers, Width = 960, Height = 950, Position = new PixelPoint(30, 30), ShowActivated = true };
            owner.Show();
            Program.Pump(Task.Delay(100));
            var mainButton = (Button)((IDictionary)Program.Field(providers, "_buttons"))["alpha"]!;
            var nativeTip = (ToolTip)ToolTip.GetTip(mainButton)!;
            Require(nativeTip.Content is string, "Main agent profiles are not built until first hover");
            ToolTip.SetIsOpen(mainButton, true);
            Program.Pump(Task.Delay(80));
            var liveProfile = (Control)nativeTip.Content!;
            Require(liveProfile.GetType().Name == "AgentToolTipView", "First hover builds the native profile from current agent data");
            var wakeTimes = (System.Collections.Generic.IDictionary<string, DateTimeOffset>)Program.Field(providers, "_wakeTimes");
            wakeTimes["alpha"] = DateTimeOffset.UtcNow.AddHours(1);
            Invoke(providers, "UpdateAgentStatus");
            Require(ReferenceEquals(nativeTip.Content, liveProfile) && ((TextBlock)Program.Field(liveProfile, "_status")).Text == "Sleeping"
                && ToolTip.GetIsOpen(mainButton), "Existing status updates refresh an open profile without replacing or closing it");
            wakeTimes.Remove("alpha");
            Invoke(providers, "UpdateAgentStatus");
            var targetButton = (Button)((IDictionary)Program.Field(providers, "_buttons"))["bravo"]!;
            var targetSettings = targetButton.ContextMenu!.Items.OfType<MenuItem>().Last();
            Require(Equals(targetSettings.Header, "Settings"), "Agent right-click menu ends with Settings");
            targetSettings.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var targetedManager = Program.Field(providers, "_manager");
            Require(((TextBox)Program.Field(targetedManager, "_name")).Text == "bravo"
                && (string)Program.Field(providers, "_selectedId") == "alpha", "Settings opens the targeted editor without switching the active browser");
            Invoke(providers, "CloseManager");
            providers.GetType().GetMethod("SetHandoffBusy")!.Invoke(providers, new object[] { true });
            targetSettings.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(providers.GetType().GetField("_manager", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(providers) == null,
                "Targeted settings respects the current file handoff guard");
            providers.GetType().GetMethod("SetHandoffBusy")!.Invoke(providers, new object[] { false });
            Require(((TextBox)Program.Field(Program.Field(providers, "_manager"), "_name")).Text == "bravo", "Deferred settings preserves the targeted agent");
            Invoke(providers, "CloseManager");

            ((Button)Program.Field(providers, "_settings")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(ToolTip.GetIsOpen(mainButton) == false, "Opening settings closes the existing agent tooltip");
            var manager = Program.Field(providers, "_manager");
            var path = Path.Combine(folder, "Workspace", "agents.xml");
            var original = File.ReadAllText(path);

            try
            {
                ((TextBox)Program.Field(manager, "_usage")).Text = "Choose the intended reasoning model.";
                Invoke(manager, "Save");
                Wait();
                Require(ReferenceEquals(nativeTip.Content, liveProfile)
                    && ((TextBlock)Program.Field(liveProfile, "_usage")).Text == "Choose the intended reasoning model.",
                    "Metadata-only saves refresh the retained profile from saved catalog data");
                ((Button)Program.Field(providers, "_settings")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                manager = Program.Field(providers, "_manager");
                original = File.ReadAllText(path);
                Invoke(manager, "SelectAgent", "bravo");
                ((TextBox)Program.Field(manager, "_notes")).Text = "Unsaved bravo note";
                Invoke(manager, "SelectAgent", "alpha");
                providers.GetType().GetMethod("SetConfigurationBusy")!.Invoke(providers, new object[] { true });
                ClickRemove();
                Wait();
                Require(DialogOwner().OwnedWindows.Count == 0 && File.ReadAllText(path) == original,
                    "Active-work guard blocks deletion without opening confirmation or changing XML");
                providers.GetType().GetMethod("SetConfigurationBusy")!.Invoke(providers, new object[] { false });
                var pendingSave = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                Program.Set(providers, "_saveTask", pendingSave.Task);
                ClickRemove();
                Require(DialogOwner().OwnedWindows.Count == 0 && ReferenceEquals(Program.Field(providers, "_saveTask"), pendingSave.Task),
                    "Removal cannot replace an in-flight settings save");
                pendingSave.SetResult(true);
                ClickRemove();
                providers.GetType().GetMethod("SetConfigurationBusy")!.Invoke(providers, new object[] { true });
                Find(Dialog(), "AgentRemoveConfirm").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait();
                Require(File.ReadAllText(path) == original && Ids().Length == 2,
                    "Activity admission is rechecked after confirmation and before persistence");
                providers.GetType().GetMethod("SetConfigurationBusy")!.Invoke(providers, new object[] { false });
                ClickRemove();
                var dialog = Dialog();
                var cancel = Find(dialog, "AgentRemoveCancel");
                Require(cancel.IsDefault && cancel.IsCancel && File.ReadAllText(path) == original,
                    "Deletion waits for explicit confirmation and defaults to Cancel");
                cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait();
                Require(File.ReadAllText(path) == original && browsers.Contains("alpha") && Ids().Length == 2,
                    "Cancelling confirmation preserves disk, draft and retained browsers");

                for (var round = 1; round < confirmationRounds; round++)
                {
                    Invoke(manager, "SelectAgent", "bravo");
                    ((TextBox)Program.Field(manager, "_notes")).Text = "";
                    Invoke(manager, "SelectAgent", "alpha");
                    Invoke(manager, "Save");
                    Wait();
                    ((Button)Program.Field(providers, "_settings")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    manager = Program.Field(providers, "_manager");
                    Invoke(manager, "SelectAgent", "bravo");
                    ((TextBox)Program.Field(manager, "_notes")).Text = "Unsaved bravo note";
                    Invoke(manager, "SelectAgent", "alpha");
                    ClickRemove();
                    Dialog().Close(false);
                    Wait();
                }

                using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    ClickRemove();
                    Find(Dialog(), "AgentRemoveConfirm").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Wait();
                }
                Require(File.ReadAllText(path) == original && Ids().Length == 2 && browsers.Contains("alpha"),
                    "A write failure preserves the agent, draft and browser instances");
                Require(((TextBlock)Program.Field(manager, "_error")).IsVisible
                    && ((TextBlock)Program.Field(manager, "_error")).Text!.StartsWith("Could not remove", StringComparison.Ordinal),
                    "Failed deletion reports the actual failure in the settings footer");
                ClickRemove();
                Find(Dialog(), "AgentRemoveConfirm").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait();
                var xml = XDocument.Load(path);
                Require(xml.Descendants("agent").Select(element => (string?)element.Attribute("id")).SequenceEqual(new[] { "bravo" }),
                    "Confirmed removal commits only the selected agent deletion to agents.xml");
                Require(xml.Descendants("notes").Single().Value == "" && ((TextBox)Program.Field(manager, "_notes")).Text == "Unsaved bravo note",
                    "Removal preserves unrelated draft edits without silently saving them");
                Require(browsers.Contains("alpha") == false && ReferenceEquals(browsers["bravo"], retainedBravo),
                    "Deleted agent pages are closed and unrelated retained browsers survive");
                Require(((Control)Program.Field(manager, "_error")).IsVisible == false,
                    "Successful removal clears a prior write failure instead of showing a stale error");
                Require(ReferenceEquals(Program.Field(providers, "_manager"), manager) && Ids().SequenceEqual(new[] { "bravo" }),
                    "The manager remains open with a valid selected surviving agent");
                Invoke(providers, "CloseManager");
                Require(XDocument.Load(path).Descendants("agent").Count() == 1,
                    "Cancel in settings cannot resurrect an already confirmed deletion");
                ((Button)Program.Field(providers, "_settings")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                manager = Program.Field(providers, "_manager");
                ClickRemove();
                Dialog().Close(false);
                Wait();
                Require(Ids().SequenceEqual(new[] { "bravo" }), "Dismissing confirmation keeps the remaining agent");
                ClickRemove();
                Find(Dialog(), "AgentRemoveConfirm").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait();
                Require(XDocument.Load(path).Descendants("agent").Any() == false && Ids().Length == 0
                    && ((Control)Program.Field(manager, "_details")).IsEnabled == false
                    && ((TextBox)Program.Field(manager, "_name")).Text == "",
                    "Removing the last agent leaves a valid empty catalog and disabled editor");
                var loaded = store.GetType().GetMethod("LoadOrCreate")!.Invoke(store, null)!;
                Require(((IEnumerable)loaded.GetType().GetProperty("Agents")!.GetValue(loaded)!).Cast<object>().Any() == false,
                    "Restart loading preserves an intentionally empty catalog");
                var restarted = (Control)Program.Create("AiBrowserTabsView", new Border(), store, settings);
                Require(((IDictionary)Program.Field(restarted, "_wakeTimes")).Count == 0,
                    "Removed agent IDs do not restart stale availability timers");
                restarted.GetType().GetMethod("CloseBrowsers")!.Invoke(restarted, null);
            }
            finally
            {
                foreach (var dialog in DialogOwner().OwnedWindows.ToArray())
                    dialog.Close(false);
                providers.GetType().GetMethod("CloseBrowsers")!.Invoke(providers, null);
                owner.Close();
            }

            Window DialogOwner()
                => providers.GetType().GetProperty("SettingsOverlay")!.GetValue(providers) as Window
                    ?? owner;

            void ClickRemove()
            {
                DialogOwner().Activate();
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (DialogOwner().IsActive == false && DateTime.UtcNow < deadline)
                    Program.Pump(Task.Delay(20));
                Require(DialogOwner().IsActive, "Removal click has an active owner, as a real pointer click would");
                ((Button)Program.Field(manager, "_remove")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }

            Window Dialog()
            {
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (DialogOwner().OwnedWindows.Any(window => AutomationProperties.GetAutomationId(window) == "AgentRemoveDialog"
                    && window.IsVisible && window.Bounds.Width > 0) == false && DateTime.UtcNow < deadline)
                    Program.Pump(Task.Delay(20));

                try
                {
                    return DialogOwner().OwnedWindows.Single(window => AutomationProperties.GetAutomationId(window) == "AgentRemoveDialog"
                        && window.IsVisible && window.Bounds.Width > 0);
                }
                catch
                {
                    Console.WriteLine($"REMOVE failed: save={((Task)Program.Field(providers, "_saveTask")).Status}, closed={Program.Field(providers, "_closed")}, busy={Program.Field(providers, "_configurationBusy")}, handoff={Program.Field(providers, "_handoffBusy")}, enabled={((Control)manager).IsEnabled}, effectiveEnabled={((Control)manager).IsEffectivelyEnabled}, ownerEnabled={owner.IsEnabled}, context={System.Threading.SynchronizationContext.Current?.GetType().Name}, selected={Program.Field(manager, "_selected")}, count={DialogOwner().OwnedWindows.Count}, error={((TextBlock)Program.Field(manager, "_error")).Text}");

                    throw;
                }
            }

            void Wait()
            {
                Program.Pump((Task)providers.GetType().GetMethod("WaitForSettingsAsync")!.Invoke(providers, null)!);
                var idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Dispatcher.UIThread.Post(() => idle.SetResult(), DispatcherPriority.Background);
                Program.Pump(idle.Task);
            }

            string[] Ids()
                => ((IEnumerable)Program.Field(manager, "_agents")).Cast<object>().Select(agent => (string)agent.GetType().GetProperty("Id")!.GetValue(agent)!).ToArray();
        }

        private static object Agent(string id)
            => Program.Create("AgentDefinitionDto", id, id, "favicon", "https://example.invalid/", "", false, "", Array.Empty<string>());

        private static Button Find(Window dialog, string id)
            => dialog.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == id);

        private static void Invoke(object target, string method, params object[] args)
            => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);

        private static void Require(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
