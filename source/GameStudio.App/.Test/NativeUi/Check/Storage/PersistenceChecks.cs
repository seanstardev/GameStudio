using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    internal static class PersistenceChecks
    {
        public static void Run(bool warningOnly = false)
        {
            var source = new DirectoryInfo(AppContext.BaseDirectory);
            while (File.Exists(Path.Combine(source.FullName, "GameStudio.sln")) == false)
                source = source.Parent
                    ?? throw new DirectoryNotFoundException(
                        "Source checkout missing.");

            var repo = source.FullName;
            var staged = Path.Combine(repo, "source", "GameStudio.Content");
            var folder = Path.Combine(AppContext.BaseDirectory, "persistence-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            var gameFolder = Path.Combine(folder, "Workspace", "games", "Willowmere");
            Directory.CreateDirectory(gameFolder);

            var shellFile = Environment.GetEnvironmentVariable("GAMESTUDIO_SHELL_HTML")
                ?? Path.Combine(staged, "Data", "index.html");

            File.Copy(shellFile, Path.Combine(folder, "Data", "index.html"));
            File.Copy(Path.Combine(staged, "Data", "Template", "game-template.html"), Path.Combine(folder, "Data", "Template", "game-template.html"));

            var gameFile = Environment.GetEnvironmentVariable("GAMESTUDIO_GAME_HTML")
                ?? Path.Combine(FixtureFolders.RequireSampleWorkspace(), "games", "Willowmere", "game.html");

            var html = File.ReadAllText(gameFile);
            var catalog = JsonNode.Parse(ContainerCodec.Read(html).CatalogJson)!;
            var main = catalog["entries"]!.AsArray().First(entry => entry!["path"]!.GetValue<string>() == "host/main.js")!;
            main["lines"]!.AsArray().Add("window.__nativeRiskStates=[];window.__stopRiskProbe=storage.subscribeAuthoringStatus(s=>__nativeRiskStates.push(s));window.__nativePersistenceProbe={game,layoutDocument,saveEdit,cancelEdit,runEditCommand,storage};");
            html = ContainerCodec.Write(ContainerCodec.ReadCatalog(catalog.ToJsonString()));
            File.WriteAllText(Path.Combine(gameFolder, "game.html"), html);
            Directory.CreateDirectory(Path.Combine(gameFolder, "state/applied"));
            const int initialHistory = 0;
            var settings = Program.Create("AppSettings", Path.Combine(folder, "Workspace"));

            FixtureFolders.Use(folder);
            settings.GetType().GetMethod("SaveOpenGames")!.Invoke(settings, new object[] { folder, new[] { "Willowmere" }, "Willowmere" });
            var store = Program.Create("AgentCatalogStore", Path.Combine(folder, "Workspace"));

            var agent = Program.Create(
                "AgentDefinitionDto",
                "fixture",
                "Private fixture",
                "https://example.invalid/icon.png",
                "https://example.invalid/",
                "Local persistence verification",
                false,
                "",
                Array.Empty<string>());

            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            store.GetType().GetMethod("Save")!.Invoke(store, new[] { Program.Create("AgentCatalogDto", agents, Array.Empty<string>()) });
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
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 60);
                var controller = (CoreWebView2Controller)Program.Field(browser, "_controller");
                var core = controller.CoreWebView2;
                var contexts = new List<ContextDto>();
                var receiver = core.GetDevToolsProtocolEventReceiver("Runtime.executionContextCreated");

                receiver.DevToolsProtocolEventReceived += (_, args) =>
                {
                    using var message = JsonDocument.Parse(args.ParameterObjectAsJson);
                    var context = message.RootElement.GetProperty("context");
                    if (context.TryGetProperty("auxData", out var auxiliary) && auxiliary.TryGetProperty("isDefault", out var isDefault) && isDefault.GetBoolean())
                    {
                        var uniqueId = context.GetProperty("uniqueId").GetString()
                            ?? throw new InvalidDataException(
                                "Missing browser context identity.");

                        contexts.Add(new ContextDto(args.SessionId, context.GetProperty("id").GetInt32(), uniqueId));
                    }
                };

                var destroyed = core.GetDevToolsProtocolEventReceiver("Runtime.executionContextDestroyed");

                destroyed.DevToolsProtocolEventReceived += (_, args) =>
                {
                    using var message = JsonDocument.Parse(args.ParameterObjectAsJson);
                    var contextId = message.RootElement.GetProperty("executionContextId").GetInt32();
                    contexts.RemoveAll(context => context.Session == args.SessionId && context.Id == contextId);
                };

                var cleared = core.GetDevToolsProtocolEventReceiver("Runtime.executionContextsCleared");
                cleared.DevToolsProtocolEventReceived += (_, args) => contexts.RemoveAll(context => context.Session == args.SessionId);

                var detached = core.GetDevToolsProtocolEventReceiver("Target.detachedFromTarget");

                detached.DevToolsProtocolEventReceived += (_, args) =>
                {
                    using var message = JsonDocument.Parse(args.ParameterObjectAsJson);
                    var session = message.RootElement.GetProperty("sessionId").GetString();
                    contexts.RemoveAll(context => context.Session == session);
                };

                var targets = core.GetDevToolsProtocolEventReceiver("Target.attachedToTarget");

                targets.DevToolsProtocolEventReceived += async (_, args) =>
                {
                    using var message = JsonDocument.Parse(args.ParameterObjectAsJson);
                    if (message.RootElement.GetProperty("targetInfo").GetProperty("type").GetString() == "iframe")
                    {
                        try
                        {
                            await core.CallDevToolsProtocolMethodForSessionAsync(message.RootElement.GetProperty("sessionId").GetString()!, "Runtime.enable", "{}");
                        }
                        catch (Exception error)
                        {
                            Console.WriteLine("Fixture frame initialization: " + error.Message);
                        }
                    }
                };

                Program.Pump(core.CallDevToolsProtocolMethodAsync("Target.setAutoAttach", "{\"autoAttach\":true,\"waitForDebuggerOnStart\":false,\"flatten\":true}"));
                Program.Pump(core.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}"));
                var id = FindGame();
                if (Evaluate("gameMode.current==='editor'&&document.getElementById('studioBar').getClientRects().length>0&&!__nativePersistenceProbe.game.editMode", id).GetBoolean() == false
                    || Evaluate("document.getElementById('editorModeBtn').getAttribute('aria-checked')==='true'").GetBoolean() == false)
                {
                    throw new InvalidOperationException(
                        "Native startup must confirm Editor tools without automatically entering manipulation.");
                }
                if (Evaluate("!!document.getElementById('authoringRiskNotice')", id).GetBoolean())
                    throw new InvalidOperationException(
                        "The game still contains a duplicate source-update warning.");

                Evaluate("__nativePersistenceProbe.storage.save('user','risk-check',{scene:'village'},{expectedRevision:null}).then(()=>true)", id);
                WaitForHistory("clearDiffsBtn", false);
                if (Evaluate("__nativeRiskStates.some(s=>s.changesAtRisk)", id).GetBoolean())
                    throw new InvalidOperationException(
                        "An ordinary User save advertised source-update risk.");

                const bool hadRecord = true;
                var original = Evaluate("__nativePersistenceProbe.game.trees[0].x", id).GetDouble();
                var edit = "const p=__nativePersistenceProbe;if(!p.game.editMode)document.getElementById('saveEditBtn').click();await p.runEditCommand(()=>p.game.setEntityPosition({kind:'tree',group:'trees',index:0,item:p.game.trees[0]},p.game.trees[0].x+15,p.game.trees[0].y));";
                Evaluate("(async()=>{" + edit + "await p.saveEdit();return p.layoutDocument.state})()", id);
                var savedFile = Path.Combine(gameFolder, "game.html");
                using var saved = ReadLayout(savedFile);
                var position = saved.RootElement.GetProperty("layout").GetProperty("trees")[0].GetProperty("x").GetDouble();
                if (Math.Abs(position - (original + 15)) > 0.01
                    || Math.Abs(position - Evaluate("__nativePersistenceProbe.game.trees[0].x", id).GetDouble()) > 0.01)
                    throw new InvalidOperationException(
                        "The real native save did not embed its placement.");

                if (Directory.GetFiles(Path.Combine(gameFolder, "state/applied"), "*.xml").Length != initialHistory + 1)
                    throw new InvalidOperationException(
                        "A Save did not create exactly one history entry.");

                WaitForHistory("undoDiffBtn");
                if (Evaluate("__nativeRiskStates.some(s=>s.changesAtRisk)", id).GetBoolean())
                    throw new InvalidOperationException(
                        "An ordinary editor save advertised source-update risk.");

                Evaluate("__stopRiskProbe();true", id);

                var firstRisk = StartRisk();

                Program.Pump((Task)browser.GetType().GetMethod("SetProjectBusyAsync")!.Invoke(browser, new object[] { true, true })!);
                if (Evaluate("!!document.getElementById('authoringRisk')").GetBoolean())
                    throw new InvalidOperationException(
                        "Source-update risk must not create the retired reload warning.");

                if (Evaluate("__nativePersistenceProbe.storage.getAuthoringStatus().then(s=>s.changesAtRisk)", id).GetBoolean() == false)
                    throw new InvalidOperationException(
                        "Actual source-update risk was not delivered.");

                StopRisk(firstRisk);
                Program.Pump((Task)browser.GetType().GetMethod("SetProjectBusyAsync")!.Invoke(browser, new object[] { true, false })!);
                if (Evaluate("__nativePersistenceProbe.storage.getAuthoringStatus().then(s=>s.changesAtRisk)", id).GetBoolean())
                    throw new InvalidOperationException(
                        "Risk did not clear while the independent busy flag stayed set.");

                if (Evaluate("!!document.getElementById('authoringRisk')").GetBoolean())
                    throw new InvalidOperationException(
                        "The retired reload warning must remain absent.");

                var resumedRisk = StartRisk();

                Program.Pump((Task)browser.GetType().GetMethod("SetProjectActiveAsync")!.Invoke(browser, new object[] { false })!);
                Program.Pump((Task)browser.GetType().GetMethod("SetProjectBusyAsync")!.Invoke(browser, new object[] { true, true })!);
                Program.Pump((Task)browser.GetType().GetMethod("SetProjectActiveAsync")!.Invoke(browser, new object[] { true })!);
                if (Evaluate("__nativePersistenceProbe.storage.getAuthoringStatus().then(s=>s.changesAtRisk)", id).GetBoolean() == false)
                    throw new InvalidOperationException(
                        "Resuming the game lost the independently cached source-update risk.");

                StopRisk(resumedRisk);
                Program.Pump((Task)browser.GetType().GetMethod("SetProjectBusyAsync")!.Invoke(browser, new object[] { false, false })!);
                Console.WriteLine("PASS Native User/Data saves never advertise update risk; risk changes independently of busy and survives suspension.");

                if (warningOnly)
                    return;

                Evaluate("gameStudioShell.reloadGame().then(()=>true)");
                id = FindGame(id);
                if (Evaluate("__nativePersistenceProbe.game.trees[0].x", id).GetDouble() != position || Evaluate("__nativePersistenceProbe.layoutDocument.state.generation", id).GetInt32() != 0)
                    throw new InvalidOperationException(
                        "Native reload did not restore the committed placement.");
                Console.WriteLine("PASS Native reload restores the committed placement");

                Evaluate("(async()=>{" + edit + "await p.cancelEdit();return true})()", id);
                if (Evaluate("__nativePersistenceProbe.game.trees[0].x", id).GetDouble() != position)
                    throw new InvalidOperationException(
                        "Cancel did not restore the confirmed layout.");
                Console.WriteLine("PASS Cancelling an editor change restores its confirmed layout");

                WaitForHistory("undoDiffBtn");
                ChangeHistory("NativeHistoryUndo");
                Console.WriteLine("Undo confirmed. Checking the restored layout.");
                WaitForPosition(original, hadRecord == false);
                Console.WriteLine("Undo layout verified. Waiting for the replacement game.");
                id = FindGame(id);
                if (Evaluate("__nativePersistenceProbe.game.trees[0].x", id).GetDouble() != original)
                    throw new InvalidOperationException(
                        "Native data Undo did not restore the exact preceding placement.");

                Console.WriteLine("Undo game verified. Checking Redo availability.");
                WaitForHistory("redoDiffBtn");
                ChangeHistory("NativeHistoryRedo");
                Console.WriteLine("Redo confirmed. Checking the saved layout.");
                WaitForPosition(position);
                id = FindGame(id);
                if (Evaluate("__nativePersistenceProbe.game.trees[0].x", id).GetDouble() != position)
                    throw new InvalidOperationException(
                        "Native data Redo did not restore the committed placement.");

                var project = ((IList)Program.Field(window, "_projects"))[0]!;
                project.GetType().GetMethod("SetStorageBusy")!.Invoke(project, new object[] { true });
                var close = (Task)window.GetType().GetMethod("CloseProjectAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, null)!;
                Program.Pump(Task.Delay(60));
                if (close.IsCompleted || Program.Field(browser, "_controller") == null)
                    throw new InvalidOperationException(
                        "Closing destroyed a browser before its storage commit drained.");

                project.GetType().GetMethod("SetStorageBusy")!.Invoke(project, new object[] { false });
                Program.Pump(close, 60);
                Console.WriteLine("PASS Native embedded Save/revision/history, reload, Cancel, exact Undo/Redo and close waiting for storage completion; copied history entries=" + initialHistory);

                string StartRisk()
                {
                    Program.Pump((Task)window.GetType().GetMethod("StartActivityAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!, 30);
                    var imports = (IDictionary)Program.Field(window, "_imports");
                    return imports.Keys.Cast<string>().Single(key => (bool)imports[key]!.GetType().GetProperty("IsBusy")!.GetValue(imports[key])!);
                }

                void StopRisk(string key)
                {
                    var request = ((IDictionary)Program.Field(window, "_imports"))[key]!;
                    var current = ((IList)Program.Field(window, "_projects"))[0]!;
                    var requests = (IDictionary)current.GetType().GetProperty("Requests")!.GetValue(current)!;
                    var pending = requests[key]!;
                    request.GetType().GetMethod("Cancel")!.Invoke(request, null);
                    Program.Pump((Task)pending.GetType().GetProperty("Completion")!.GetValue(pending)!, 30);
                }

                void WaitForHistory(string button, bool enabled = true)
                {
                    for (var attempt = 0; attempt < 300; attempt++)
                    {
                        var current = ((IList)Program.Field(window, "_projects"))[0]!;
                        var history = (Control)current.GetType().GetProperty("HistoryPane")!.GetValue(current)!;

                        var action = (Button)Program.Field(history, button == "redoDiffBtn"
                            ? "_redo"
                            : "_undo");

                        if (enabled && action.IsEnabled == false)
                        {
                            var pin = history.GetVisualDescendants().OfType<Button>()
                                .FirstOrDefault(item => AutomationProperties.GetAutomationId(item)?.StartsWith("HistoryPin-", StringComparison.Ordinal) == true);

                            pin?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        }
                        if (action.IsEnabled == enabled && Evaluate("gameStudioShell.canReload()").GetBoolean())
                            return;

                        Program.Pump(Task.Delay(50));
                    }
                    throw new InvalidOperationException(
                        "History did not refresh its current action: " + button);
                }

                void ChangeHistory(string actionId)
                {
                    var current = ((IList)Program.Field(window, "_projects"))[0]!;
                    var history = (Control)current.GetType().GetProperty("HistoryPane")!.GetValue(current)!;
                    var panels = (Control)current.GetType().GetProperty("Panels")!.GetValue(current)!;
                    panels.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == "ProjectPanel-History")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Pump(Task.Delay(50));
                    history.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == actionId)
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    for (var attempt = 0; attempt < 300 && window.OwnedWindows.Any() == false; attempt++)
                        Program.Pump(Task.Delay(20));
                    var confirmation = window.OwnedWindows.Single();
                    OverlayLoadingChecks.WaitReady(confirmation);
                    confirmation.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == "HistoryConfirmationConfirm")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    for (var attempt = 0; attempt < 600 && (bool)Program.Field(history, "_busy"); attempt++)
                        Program.Pump(Task.Delay(50));
                    if ((bool)Program.Field(history, "_busy"))
                        throw new TimeoutException(
                            "Native history did not finish its confirmed operation.");
                }

                void WaitForPosition(double expected, bool allowMissing = false)
                {
                    for (var attempt = 0; attempt < 300; attempt++)
                    {
                        if (File.Exists(savedFile) == false)
                        {
                            if (allowMissing && Evaluate("gameStudioShell.canReload()").ValueKind == JsonValueKind.True)
                                return;

                            Program.Pump(Task.Delay(50));
                            continue;
                        }
                        using var record = ReadLayout(savedFile);
                        var value = record.RootElement.GetProperty("layout").GetProperty("trees")[0].GetProperty("x").GetDouble();
                        if (value == expected && Evaluate("gameStudioShell.canReload()").ValueKind == JsonValueKind.True)
                            return;

                        Program.Pump(Task.Delay(50));
                    }
                    throw new InvalidOperationException(
                        "Native history did not finish restoring the expected data record.");
                }

                ContextDto FindGame(ContextDto? previous = null)
                {
                    for (var attempt = 0; attempt < 200; attempt++)
                    {
                        foreach (var context in contexts.ToArray())
                        {
                            if (context == previous)
                                continue;

                            try
                            {
                                if (Evaluate("!!window.__nativePersistenceProbe", context).ValueKind == JsonValueKind.True)
                                    return context;
                            }
                            catch (Exception error) when (error is InvalidOperationException or ArgumentException)
                            {
                                contexts.Remove(context);
                            }
                        }
                        Program.Pump(Task.Delay(50));
                    }
                    throw new InvalidOperationException(
                        "The copied game's persistence composition did not initialize.");
                }

                JsonElement Evaluate(string expression, ContextDto? context = null)
                {
                    var arguments = new JsonObject { ["expression"] = expression, ["returnByValue"] = true, ["awaitPromise"] = true };
                    if (context != null)
                        arguments["contextId"] = context.Id;

                    var task = string.IsNullOrEmpty(context?.Session)
                        ? core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", arguments.ToJsonString())
                        : core.CallDevToolsProtocolMethodForSessionAsync(context.Session, "Runtime.evaluate", arguments.ToJsonString());

                    Program.Pump(task, 60);
                    using var reply = JsonDocument.Parse(task.Result);
                    if (reply.RootElement.TryGetProperty("exceptionDetails", out var error))
                        throw new InvalidOperationException(error.ToString());

                    return reply.RootElement.GetProperty("result").TryGetProperty("value", out var value)
                        ? value.Clone()
                        : default;
                }
            }
            catch (Exception error)
            {
                Console.WriteLine("Persistence verification failed before cleanup: " + error);

                throw;
            }
            finally
            {
                foreach (var project in ((IList)Program.Field(window, "_projects")).Cast<object>().ToArray())
                {
                    project.GetType().GetMethod("SetStorageBusy")!.Invoke(project, new object[] { false });
                }
                window.Close();
                for (var attempt = 0; attempt < 300 && (bool)Program.Field(window, "_closeReady") == false; attempt++)
                    Program.Pump(Task.Delay(50));
                if ((bool)Program.Field(window, "_closeReady") == false)
                    throw new InvalidOperationException(
                        "The private persistence window did not close cleanly.");
                if (Path.GetFullPath(folder).StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase) == false)
                    throw new InvalidOperationException(
                        "Fixture cleanup escaped its private directory.");

                FixtureFolders.Delete(folder);
            }
        }

        private sealed record ContextDto
        {
            public string Session { get; }
            public int Id { get; }
            public string UniqueId { get; }

            public ContextDto(string session, int id, string uniqueId)
            {
                ArgumentNullException.ThrowIfNull(session);
                ArgumentNullException.ThrowIfNull(uniqueId);
                Session = session;
                Id = id;
                UniqueId = uniqueId;
            }
        }

        private static JsonDocument ReadLayout(string htmlFile)
        {
            var container = ContainerCodec.Read(File.ReadAllText(htmlFile));

            return JsonDocument.Parse(container.Resources.Single(item => item.Path == "data/scene-layout.json").Text);
        }
    }
}
