using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class GameStartupChecks
    {
        public static void Run()
        {
            var repo = FixtureFolders.Checkout;
            var folder = Path.Combine(AppContext.BaseDirectory, "game-startup-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            var gameFolder = Path.Combine(folder, "Workspace", "games", "Fixture");
            Directory.CreateDirectory(gameFolder);
            var shell = File.ReadAllText(Path.Combine(repo, "source", "GameStudio.Content", "Data", "index.html"));
            const string initialRead = "services.storage(context.request)";
            if (shell.Contains(initialRead, StringComparison.Ordinal) == false)
                throw new InvalidOperationException("The private startup test hook no longer matches the maintained shell.");

            File.WriteAllText(Path.Combine(folder, "Data", "index.html"), shell.Replace(initialRead,
                "(async()=>{if(context.request.action==='ready'){window.fixtureInitialStorageRequest=true;await new Promise(resolve=>setTimeout(resolve,2000));}return services.storage(context.request);})()", StringComparison.Ordinal));
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Workspace", "games", "Willowmere", "game.html"), Path.Combine(gameFolder, "game.html"));
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Template", "game-template.html"), Path.Combine(folder, "Data", "Template", "game-template.html"));
            var secondFolder = Path.Combine(folder, "Workspace", "games", "Second");
            Directory.CreateDirectory(secondFolder);
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Template", "game-template.html"), Path.Combine(secondFolder, "game.html"));
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Agent", "agent-reference.txt"), Path.Combine(folder, "Data", "Agent", "agent-reference.txt"));
            var settings = Program.Create("AppSettings", Path.Combine(folder, "Workspace"));

            FixtureFolders.Use(folder);
            Call(settings, "SaveOpenGames", folder, new[] { "Fixture", "Second" }, "Fixture");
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
                var projects = ((IList)Program.Field(window, "_projects")).Cast<object>().ToArray();
                var first = projects.Single(item => (string)item.GetType().GetProperty("Name")!.GetValue(item)! == "Fixture");
                var browser = first.GetType().GetProperty("Browser")!.GetValue(first)!;
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 30);
                var firstCore = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                var bridgeReady = false;
                for (var attempt = 0; attempt < 300; attempt++)
                {
                    var declaration = firstCore.ExecuteScriptAsync("window.gameStudioDesktop?.protocol==='gamestudio.wrapper-host/v1'");
                    Program.Pump(declaration, 10);
                    if (declaration.Result == "true")
                    {
                        bridgeReady = true;
                        break;
                    }
                    Program.Pump(Task.Delay(25));
                }
                Check(bridgeReady, "The trusted wrapper receives its native declaration before startup");

                var startupProbe = firstCore.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                    JsonSerializer.Serialize(new
                    {
                        expression = "(async()=>{const bridge=window.gameStudioDesktop;const reply=await bridge.request('host-startup');const config=reply.value;const source=await bridge.request('game-source',{hostSessionId:config.hostSessionId});return {protocol:bridge.protocol,config,source:{ok:source.ok,hostSessionId:source.value.hostSessionId,gameId:source.value.gameId,loadId:source.value.loadId,name:source.value.name}};})()",
                        awaitPromise = true,
                        returnByValue = true
                    }));

                Program.Pump(startupProbe, 30);
                using var startupReply = JsonDocument.Parse(startupProbe.Result);
                var startupValue = startupReply.RootElement.GetProperty("result").GetProperty("value");
                var startupConfig = startupValue.GetProperty("config");
                var sourceValue = startupValue.GetProperty("source");
                Check(startupValue.GetProperty("protocol").GetString() == "gamestudio.wrapper-host/v1"
                    && startupConfig.GetProperty("modes").GetProperty("initial").GetString() == "editor"
                    && startupConfig.GetProperty("storage").GetProperty("owner").GetString() == "host",
                    "The real native bridge declares the versioned Editor/host-storage startup contract");
                Check(sourceValue.GetProperty("ok").GetBoolean()
                    && sourceValue.GetProperty("hostSessionId").GetString() == startupConfig.GetProperty("hostSessionId").GetString()
                    && sourceValue.GetProperty("gameId").GetString() == startupConfig.GetProperty("game").GetProperty("id").GetString()
                    && sourceValue.GetProperty("loadId").GetString()?.Length == 64,
                    "Native source replies correlate the host session, open game and content hash");
                var pending = false;
                for (var attempt = 0; attempt < 300; attempt++)
                {
                    var probe = firstCore.ExecuteScriptAsync("window.fixtureInitialStorageRequest===true");
                    Program.Pump(probe, 10);
                    if (probe.Result == "true")
                    {
                        pending = true;
                        break;
                    }
                    Program.Pump(Task.Delay(25));
                }
                Check(pending, "The real game has an initial storage request awaiting acknowledgement");
                var second = projects.Single(item => (string)item.GetType().GetProperty("Name")!.GetValue(item)! == "Second");
                Program.Pump((Task)Call(window, "ActivateGameAsync", second)!, 30);
                Check((bool)Program.Field(browser, "_gameStartupPending") && firstCore.IsSuspended == false,
                    "Native startup admission keeps a hidden game awake while its initial storage reply is pending");
                Program.Pump(Task.Delay(33000), 40);
                Check((bool)Program.Field(browser, "_gameStartupPending") == false,
                    "Final game readiness releases the startup hold before returning to the tab");
                Program.Pump((Task)Call(window, "ActivateGameAsync", first)!, 30);
                var ready = false;
                for (var attempt = 0; attempt < 200; attempt++)
                {
                    var read = firstCore.ExecuteScriptAsync("document.getElementById('gameModeStatus')?.textContent||''");
                    Program.Pump(read, 10);

                    var status = JsonSerializer.Deserialize<string>(read.Result)
                        ?? "";

                    if (status.Contains("acknowledgement", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Reproduced startup failure after inactive restoration: " + status);
                    if (status == "Authoring tools enabled")
                    {
                        ready = true;
                        break;
                    }
                    Program.Pump(Task.Delay(50));
                }
                Check(ready, "A restored game completes storage/mode/lifecycle startup before inactive suspension and resumes without timeout");
                var transitions = new List<string>();
                browser.GetType().GetEvent("GameStartupChangedEvt")!.AddEventHandler(browser, (Action<string>)transitions.Add);
                var previousSession = (string)Program.Field(browser, "_gameStartupSession");
                var nextSession = Guid.NewGuid().ToString();
                var version = (long)Program.Field(browser, "_gameStartupVersion");
                State("loading", nextSession, version + 1);
                State("ready", previousSession, version + 2);
                Check((bool)Program.Field(browser, "_gameStartupPending"), "A stale frame's completion cannot release a newer startup hold");
                State("failed", nextSession, version + 3, "Fixture startup failure");
                Check((bool)Program.Field(browser, "_gameStartupPending") == false
                    && transitions.Any(item => item.Contains("Fixture startup failure", StringComparison.Ordinal)),
                    "Failure releases startup admission and reports its bounded reason");
                Check(((Control)Program.Field(window, "_notice")).IsVisible
                    && (bool)browser.GetType().GetProperty("CanCaptureGameScreenshot")!.GetValue(browser)!,
                    "A responsive failed game has native repair feedback and permits screenshots for its repair request");
                State("loading", previousSession, version + 1);
                Check((bool)Program.Field(browser, "_gameStartupPending") == false, "Older state versions cannot restart a settled startup hold");

                void State(string phase, string sessionId, long sequence, string reason = "")
                {
                    var payload = JsonSerializer.Serialize(new { phase, sessionId, version = sequence, reason });
                    var expression = "window.gameStudioDesktop.request('game-startup-state'," + payload + ")";

                    var request = firstCore.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                        JsonSerializer.Serialize(new { expression, awaitPromise = true, returnByValue = true }));

                    Program.Pump(request, 10);
                    using var reply = JsonDocument.Parse(request.Result);
                    Check(reply.RootElement.GetProperty("result").GetProperty("value").GetProperty("ok").GetBoolean(),
                        "Trusted startup transition receives its native acknowledgement");
                }


            }
            finally
            {
                window.Close();
                for (var attempt = 0; attempt < 300 && (bool)Program.Field(window, "_closeReady") == false; attempt++)
                    Program.Pump(Task.Delay(50));

                Check((bool)Program.Field(window, "_closeReady"), "The isolated native workspace drains and closes cleanly");
            }

        }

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
