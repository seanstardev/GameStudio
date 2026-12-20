using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class AgentSaveActivityChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "agent-save-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));
            var template = File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"));
            foreach (var name in new[] { "Alpha", "Beta", "Gamma" })
                Program.Pump(workspace.CreateAsync(name, template));
            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            Call(settings, "SaveOpenGames", root, new[] { "Alpha", "Beta", "Gamma" }, "Alpha");
            var store = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));

            var agent = Program.Create("AgentDefinitionDto", "first", "First", "favicon", "https://agent-settings.invalid/first", "Fixture", false, "", Array.Empty<string>());
            var other = Program.Create("AgentDefinitionDto", "other", "Other", "favicon", "https://agent-settings.invalid/other", "Fixture", false, "", Array.Empty<string>());
            var agents = Array.CreateInstance(agent.GetType(), 2);
            agents.SetValue(agent, 0);
            agents.SetValue(other, 1);
            Call(store, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            var main = (Window)Program.Create("MainWindowView");
            Program.Set(main, "_settings", settings);
            Program.Set(main, "_agentCatalog", store);
            main.Position = new PixelPoint(-3000, 30);
            main.ShowActivated = false;
            var configured = new HashSet<CoreWebView2>();

            try
            {
                main.Show();
                Program.Pump((Task)Program.Field(main, "_startupTask"), 90);
                var projects = ((IEnumerable)Program.Field(main, "_projects")).Cast<object>().ToArray();
                var providers = Program.Field(main, "_providers");
                var firstRequest = Start(projects[0], "first");
                var secondRequest = Start(projects[1], "first");
                var otherRequest = Start(projects[0], "other");
                var resources = (IDictionary)Program.Field(main, "_resources");
                var browser = Prepare(projects[2], "first");
                // Exercise retained listeners without trying to select the retired Resource prompt.
                void StartResource(string text)
                {
                    var id = "resource-" + Guid.NewGuid().ToString("N");
                    var library = new ResourceLibraryStore(Path.Combine(root, "Workspace"));
                    var session = Program.Create("ResourceRequestSession", projects[2], browser, library, "First", text, "", id, Program.Field(main, "_log"));

                    Program.Pump((Task)Call(browser, "BeginDiffWatchAsync", Property(session, "Packet"))!, 30);
                    resources.Add(id, session);

                    Call(Property(projects[2], "Activities"), "BeginForAgent", id, "First", Property(projects[2], "Name"), text, Call(providers, "AgentFor", browser)!);
                    session.GetType().GetEvent("ChangedEvt")!.AddEventHandler(session, (Action)(() => Call(main, "ResourceChanged", session)));
                    Call(session, "Start");
                    Call(main, "UpdatePostControls");
                }

                StartResource("Collect a fixture");
                Check(resources.Count == 1, "A resource listener is included alongside cross-game patch activities");
                var readyResource = resources.Values.Cast<object>().Single();
                var readyId = (string)Property(readyResource, "Id");
                Program.Pump((Task)Call(main, "ActivateGameAsync", projects[0])!, 30);
                var resourceCore = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;

                var readyReply = "GAMESTUDIO_RESOURCE_BEGIN:" + readyId
                    + "\nNAME: Keep this resource\nDESCRIPTION: Acquired fixture\nPAYLOAD: INLINE\nFILENAME: story.txt\nCONTENT:\nKeep me.\nGAMESTUDIO_RESOURCE_END:" + readyId;

                Program.Pump(resourceCore.ExecuteScriptAsync("(()=>{const pre=document.createElement('pre');pre.textContent="
                    + JsonSerializer.Serialize(readyReply) + ";document.body.append(pre)})()"));
                Until(() => readyResource.GetType().GetProperty("Bundle")!.GetValue(readyResource) != null);
                Prepare(projects[2], "first");
                StartResource("Collect another fixture");
                Check(resources.Count == 2, "An acquired resource is retained alongside a new waiting resource");

                foreach (var until in new DateTimeOffset?[] { DateTimeOffset.UtcNow.AddDays(2), null })
                {
                    Call(providers, "BeginSleepChange", "first", until);
                    WaitSave();
                    Check(Busy(firstRequest) && Busy(secondRequest) && Busy(otherRequest) && resources.Count == 2,
                        "Changing availability preserves live patch and resource activities across games");
                    var spinner = (Control)((IDictionary)Program.Field(providers, "_indicators"))["first"]!;
                    var sleep = (Control)((IDictionary)Program.Field(providers, "_sleepIndicators"))["first"]!;
                    Check(spinner.IsVisible && sleep.IsVisible == false,
                        "Activity spinner retains precedence over ZZ after an availability change");
                }

                var manager = Open();
                ((Avalonia.Controls.Primitives.ToggleButton)Program.Field(manager, "_resourceRole")).IsChecked = true;
                var formatView = Program.Field(manager, "_diffFormat");
                Call(formatView, "Select", Enum.Parse(formatView.GetType().GetProperty("Selected")!.PropertyType, "V4A"));
                ((TextBox)Program.Field(manager, "_description")).Text = "Safe metadata while agents work";
                ((TextBox)Program.Field(manager, "_name")).Text = "Renamed first";
                Call(manager, "Save");
                WaitSave();
                Check(Busy(firstRequest) && Busy(secondRequest) && Busy(otherRequest) && Owned(main).Any() == false,
                    "Cosmetic edits save without cancellation while all agents are working");
                Check(File.ReadAllText(Path.Combine(root, "Workspace", "agents.xml")).Contains("<diffFormat>v4a</diffFormat>", StringComparison.Ordinal)
                    && (string)Property(Property(firstRequest, "Packet"), "OutgoingFormat") == "aider",
                    "Changing an agent's diff format saves without rewriting or canceling the already-running request's selection");

                manager = Open();
                ((TextBox)Program.Field(manager, "_name")).Text = "First";
                Call(manager, "Save");
                WaitSave();
                manager = Open();
                Disable(manager, true);
                var original = File.ReadAllText(Path.Combine(root, "Workspace", "agents.xml"));
                var transport = Program.Field(browser, "_postingTransport");
                var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                Program.Set(transport, "_pending", pending.Task);
                Call(manager, "Save");
                WaitSave();
                Check(Owned(main).Any(window => AutomationProperties.GetAutomationId(window) == "AgentActivitiesDialog") == false && Busy(firstRequest) && Busy(secondRequest) && Busy(otherRequest)
                    && resources.Count == 2 && File.ReadAllText(Path.Combine(root, "Workspace", "agents.xml")) == original,
                    "A pending native posting command preserves the draft, catalog and listeners without cancellation");
                pending.SetResult("{}");
                Call(manager, "Save");
                var dialog = Dialog("AgentActivitiesDialog");
                Check(FindButton(dialog, "AgentActivitiesNo").IsDefault, "Activity cancellation defaults to No");
                Program.Pump(Task.Delay(50));

                using (var image = new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width, (int)dialog.Bounds.Height)))
                {
                    image.Render(dialog);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "agent-activity-confirmation.png"));
                }

                Click(dialog, "AgentActivitiesNo");
                WaitSave();
                Check(File.ReadAllText(Path.Combine(root, "Workspace", "agents.xml")) == original
                    && Busy(firstRequest) && Busy(secondRequest) && Busy(otherRequest) && resources.Count == 2,
                    "No retains the catalog, settings draft and every activity across games");
                Check(ReferenceEquals(Program.Field(providers, "_manager"), manager), "Declining cancellation keeps the settings editor open");

                Call(manager, "Save");
                Click(Dialog("AgentActivitiesDialog"), "AgentActivitiesYes");
                WaitSave();
                Check(Busy(otherRequest) && ((IDictionary)Program.Field(main, "_imports")).Count == 1
                    && resources.Count == 1 && ReferenceEquals(resources[readyId], readyResource),
                    "Yes cancels and drains only the changed agent's patch/resource listeners across all games");
                Check(((IDictionary)Program.Field(providers, "_buttons")).Contains("first") == false && Disabled(),
                    "Disabling commits to agents.xml only after activity cancellation");

                manager = Open();
                Disable(manager, false);
                Call(manager, "Save");
                WaitSave();
                Check(Busy(otherRequest) && Disabled() == false, "Re-enabling an idle agent does not interrupt another busy agent");

                var urlRequest = Start(projects[1], "first");
                manager = Open();
                ((TextBox)Program.Field(manager, "_url")).Text = "https://agent-settings.invalid/changed";
                Call(manager, "Save");
                Click(Dialog("AgentActivitiesDialog"), "AgentActivitiesYes");
                WaitSave();
                Check(Busy(otherRequest) && Busy(urlRequest) == false, "URL edits use the same targeted activity cancellation");
                var changedCore = ((CoreWebView2Controller)Program.Field(Property(urlRequest, "Agent"), "_controller")).CoreWebView2;
                Until(() => changedCore.Source == "https://agent-settings.invalid/changed");
                Check(Busy(otherRequest), "Updating retained browser URLs preserves unrelated listeners");

                var failedSaveRequest = Start(projects[1], "first");
                manager = Open();
                Disable(manager, true);
                var catalogPath = Path.Combine(root, "Workspace", "agents.xml");
                original = File.ReadAllText(catalogPath);

                using (var held = new FileStream(catalogPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Call(manager, "Save");
                    Click(Dialog("AgentActivitiesDialog"), "AgentActivitiesYes");
                    WaitSave();
                    Check(File.ReadAllText(catalogPath) == original && Disabled() == false
                        && Busy(failedSaveRequest) == false && Busy(otherRequest)
                        && ReferenceEquals(Program.Field(providers, "_manager"), manager),
                        "A failed catalog write preserves the draft and original catalog after the authorized cancellation");
                }
                Call(manager, "Save");
                WaitSave();
                manager = Open();
                Disable(manager, false);
                Call(manager, "Save");
                WaitSave();

                var removing = Start(projects[1], "first");
                manager = Open();

                var currentAgent = ((IEnumerable)Property(Program.Field(providers, "_catalog"), "Agents")).Cast<object>()
                    .Single(item => (string)Property(item, "Id") == "first");

                Call(providers, "BeginRemoveAgent", currentAgent);
                Click(Dialog("AgentRemoveDialog"), "AgentRemoveConfirm");
                Click(Dialog("AgentActivitiesDialog"), "AgentActivitiesNo");
                WaitSave();
                Check(Busy(removing) && ((IDictionary)Program.Field(providers, "_buttons")).Contains("first"),
                    "Declining cancellation during removal retains the agent and its activity");
                Call(providers, "BeginRemoveAgent", currentAgent);
                Click(Dialog("AgentRemoveDialog"), "AgentRemoveConfirm");
                Click(Dialog("AgentActivitiesDialog"), "AgentActivitiesYes");
                WaitSave();
                Check(Busy(otherRequest) && Busy(removing) == false && resources.Count == 1
                    && XDocument.Load(Path.Combine(root, "Workspace", "agents.xml")).Descendants("agent")
                        .All(item => (string?)item.Attribute("id") != "first"),
                    "Confirmed removal drains its activities, preserves acquired resources and leaves other agents working");

                object Open()
                {
                    Call(providers, "OpenManagerForAgent", "first");

                    return Program.Field(providers, "_manager");
                }

                void WaitSave()
                    => Program.Pump((Task)Call(providers, "WaitForSettingsAsync")!, 30);

                bool Disabled()
                    => (string?)XDocument.Load(Path.Combine(root, "Workspace", "agents.xml")).Descendants("agent")
                        .Single(item => (string?)item.Attribute("id") == "first").Attribute("disabled") == "true";

                object Start(object project, string id)
                {
                    Prepare(project, id);
                    Program.Pump((Task)Call(main, "StartActivityAsync")!, 30);

                    return ((IDictionary)Property(project, "Requests")).Values.Cast<object>()
                        .Single(request => (string)Property(request, "Provider") == (id == "first"
                            ? "First"
                            : "Other"));
                }

                object Prepare(object project, string id)
                {
                    Program.Pump((Task)Call(main, "ActivateGameAsync", project)!, 30);
                    Call(providers, "RestoreSelection", id);
                    var page = Property(providers, "ActiveBrowser");
                    Program.Pump((Task)Property(page, "WhenInitialized"), 30);
                    var core = ((CoreWebView2Controller)Program.Field(page, "_controller")).CoreWebView2;
                    if (configured.Add(core))
                    {
                        core.AddWebResourceRequestedFilter("https://agent-settings.invalid/*", CoreWebView2WebResourceContext.All);

                        core.WebResourceRequested += (_, args) => args.Response = core.Environment.CreateWebResourceResponse(
                            new MemoryStream(Encoding.UTF8.GetBytes("<!doctype html><textarea id='editor' style='width:500px;height:150px'></textarea>")),
                            200, "OK", "Content-Type: text/html; charset=utf-8");
                    }
                    Call(page, "Navigate", new Uri("https://agent-settings.invalid/" + id));
                    Until(() =>
                    {
                        var ready = core.ExecuteScriptAsync("!!document.querySelector('#editor')");
                        Program.Pump(ready);

                        return ready.Result == "true";
                    });

                    return page;
                }

                bool Busy(object request)
                {
                    var imports = (IDictionary)Program.Field(main, "_imports");
                    var key = Property(Property(request, "Packet"), "ActivityId");

                    return imports.Contains(key) && (bool)Property(imports[key]!, "IsBusy");
                }

                Window Dialog(string type)
                {
                    Until(() => Owned(main).Any(window => AutomationProperties.GetAutomationId(window) == type));

                    return Owned(main).Single(window => AutomationProperties.GetAutomationId(window) == type);
                }
            }
            finally
            {
                foreach (var dialog in Owned(main).Reverse().ToArray())
                    dialog.Close(false);
                var resources = (IDictionary)Program.Field(main, "_resources");
                foreach (var resource in resources.Values.Cast<object>().ToArray())
                    Program.Pump(((ValueTask)Call(resource, "DisposeAsync")!).AsTask());
                resources.Clear();

                var imports = (IDictionary)Program.Field(main, "_imports");
                foreach (var session in imports.Values.Cast<object>().ToArray())
                    Call(session, "Cancel");
                main.Close();
                Program.Pump((Task)Call(main, "CloseProjectAsync")!, 30);
                FixtureFolders.Delete(root);
            }
        }

        private static void Disable(object manager, bool value)
        {
            var toggle = (ToggleButton)Program.Field(manager, "_enabled");
            toggle.IsChecked = !value;
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static IEnumerable<Window> Owned(Window owner)
            => owner.OwnedWindows.SelectMany(window => new[] { window }.Concat(Owned(window)));

        private static Button FindButton(Window dialog, string id)
            => dialog.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == id);

        private static void Click(Window dialog, string id)
            => FindButton(dialog, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object? Call(object owner, string name, params object?[] arguments)
            => owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(owner, arguments);

        private static void Until(Func<bool> ready)
        {
            var clock = Stopwatch.StartNew();
            while (ready() == false && clock.Elapsed < TimeSpan.FromSeconds(15))
                Program.Pump(Task.Delay(30));
            Check(ready(), "The agent-settings fixture reached its expected state");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
