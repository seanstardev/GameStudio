using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class SaveIsolationChecks
    {
        internal static void Run(Guid id)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "isolation-" + id.ToString("N"));
            var project = Path.Combine(root, "Workspace", "games", "Fixture");
            var game = Path.Combine(project, "game.html");

            if (Directory.Exists(root) == false)
            {
                FixtureFolders.Directories(root);
                Directory.CreateDirectory(project);
                var data = Path.Combine(FixtureFolders.Checkout, "source", "GameStudio.Content", "Data");
                File.Copy(Path.Combine(data, "index.html"), Path.Combine(root, "Data", "index.html"));
                File.Copy(Path.Combine(data, "Agent", "agent-reference.txt"), Path.Combine(root, "Data", "Agent", "agent-reference.txt"));
                File.Copy(Path.Combine(data, "Template", "game-template.html"), game);
            }

            var content = Program.Create("StudioContent", root);
            var address = (Uri)content.GetType().GetProperty("IndexUri")!.GetValue(content)!;

            var service = Assembly.Load("GameStudio.App").GetType("GameStudio.App.EngineBridgeService")!;
            service.GetMethod("Start")!.Invoke(null, null);
            var bridge = service.GetProperty("Current")!.GetValue(null)!;

            void VerifyBridge()
            {
                if ((int)service.GetProperty("Failed")!.GetValue(bridge)! != 0)
                    throw new InvalidOperationException(
                        "Engine bridge failed.");
            }

            var opening = (Task)Assembly.Load("GameStudio.App").GetType("GameStudio.App.NativeProjectEngine")!
                .GetMethod("OpenAsync")!.Invoke(null, new object[] { root, "Fixture", CancellationToken.None })!;

            Program.Pump(opening);
            var engine = opening.GetType().GetProperty("Result")!.GetValue(opening)!;
            using var files = (IDisposable)Program.Create("ProjectFilesProxy", root, true, "Fixture", true);
            files.GetType().GetMethod("AttachEngine")!.Invoke(files, new[] { engine });
            var browser = (Control)Program.Create("BrowserView", "save-isolation-" + Guid.NewGuid().ToString("N"));
            using var gate = new SemaphoreSlim(1, 1);
            browser.GetType().GetMethod("EnableProjectBridge")!.Invoke(browser, new object[] { files, content, gate });
            var window = new Window { Width = 1000, Height = 720, Position = new PixelPoint(-3000, 30), ShowActivated = false, Content = browser };
            browser.GetType().GetEvent("StorageBusyRequestedEvt")!.AddEventHandler(browser, new Func<bool, bool>(_ => true));
            window.Show();

            try
            {
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 40);
                var controller = (CoreWebView2Controller)Program.Field(browser, "_controller");
                var core = controller.CoreWebView2;
                // Register before the Game API so a test can drop a reply before delivery.
                Program.Pump(core.AddScriptToExecuteOnDocumentCreatedAsync(
                    "window.addEventListener('message', event => window.milestoneIntercept?.(event))"));
                CoreWebView2Frame? gameFrame = null;
                core.FrameCreated += (_, args) => gameFrame = args.Frame;
                browser.GetType().GetMethod("Navigate")!.Invoke(browser, new object[] { address });
                var records = (PrivateRecordStore)engine.GetType().GetProperty("PrivateRecords")!.GetValue(engine)!;
                WaitForGame();
                Frame("gameStorage.ready().then(()=>window.storageTestReady=true);true");
                Wait(() => Frame("window.storageTestReady") == "True");
                VerifyBridge();
                Console.WriteLine("ISOLATION ready");

                // Only the fixed operations below run inside this disposable game.
                while (true)
                {
                    var input = Task.Run(Console.ReadLine);
                    Program.Pump(input, 120);
                    var command = input.Result;
                    if (command is null or "close")
                        return;

                    if (command == "parity")
                    {
                        var session = (ProjectSession)engine.GetType().GetProperty("Session")!.GetValue(engine)!;
                        var added = session.WriteAuthoredAsync("probe", "{\"door\":42}", null);
                        Program.Pump(added, 40);
                        var revision = added.Result.Record!.Revision;
                        Program.Pump(session.WriteAuthoredAsync("probe", "{\"door\":42}", revision), 40);
                        Program.Pump(session.WriteAuthoredAsync("probe", null, revision, true), 40);
                        var put = records.WriteAsync("user", "extra", "{\"score\":19}", null);
                        Program.Pump(put);
                        VerifyBridge();
                        var conflict = records.WriteAsync("user", "extra", "{\"score\":20}", null);
                        Wait(() => conflict.IsCompleted);
                        if (conflict.Exception?.GetBaseException() is not RecordConflictException)
                            throw new InvalidOperationException(
                                "Expected a conflicting User revision.");

                        var replaced = records.WriteAsync("user", "extra", JsonSerializer.Serialize(new { text = new string('x', 65536) }),
                            put.Result.Record!.Revision);

                        Program.Pump(replaced);
                        Program.Pump(records.WriteAsync("user", "extra", null, replaced.Result.Record!.Revision, true));
                        Program.Pump(records.WriteAsync("user", "extra", null, null, true));
                        VerifyBridge();
                        var deleted = records.ReadAsync("user", "extra");
                        Program.Pump(deleted);
                        if (deleted.Result != null)
                            throw new InvalidOperationException(
                                "The deleted User record is still present.");

                        Program.Pump(records.WriteAsync("user", "slot-1", "{\"score\":808}", null));
                        service.GetMethod("Stop")!.Invoke(null, null);
                        var offline = records.WriteAsync("user", "offline", "true", null);
                        Wait(() => offline.IsCompleted);
                        if (offline.Exception?.GetBaseException() is not IOException || File.Exists(Path.Combine(project, "user", "offline.json")))
                            throw new InvalidOperationException(
                                "The stopped planner must fail without a native fallback.");

                        Console.WriteLine("ISOLATION unavailable");
                        return;
                    }

                    if (command == "reset")
                    {
                        var listing = records.ListAsync("user");
                        Program.Pump(listing);
                        if (listing.Result.Count != 1)
                            throw new InvalidOperationException(
                                "Expected exactly one reviewed User record.");

                        // Studio navigates the existing iframe. Check the document changed.
                        Frame("window.beforeReset = true");

                        var reset = (Task)browser.GetType().GetMethod("ResetUserSavesAsync")!
                            .Invoke(browser, new object[] { engine, listing.Result })!;

                        Program.Pump(reset, 40);
                        WaitForGame();
                        Wait(() => Frame("typeof window.beforeReset") == "undefined");
                    }

                    var action = command switch
                    {
                        "resume" or "shrine" or "conflict" or "lost" or "quota" =>
                            "return await window.milestoneTest('" + command + "');",
                        "read" or "reset" => "",
                        "save" => "await c.save('user','slot-1',{score:101},{expectedRevision:null});",
                        "recreate" => "await c.save('user','slot-1',{score:102},{expectedRevision:null});",
                        _ => throw new InvalidOperationException(
                            "Unexpected isolation command.")
                    };

                    var probe = "(async()=>{const c=await gameStorage.ready();"
                        + "if(!c.userStatus().canSave)throw Error(c.userStatus().reason);"
                        + action + "const r=await c.read('user','slot-1');return r===null?'empty':String(r.payload.score);})()";

                    Frame("window.isolationResult=null;" + probe
                        + ".then(v=>window.isolationResult=v,e=>window.isolationResult='error '+e.message);true");

                    Wait(() => Frame("window.isolationResult") != null);
                    VerifyBridge();
                    Console.WriteLine("ISOLATION " + Frame("window.isolationResult"));
                }

                void WaitForGame()
                {
                    Wait(() => (string)Program.Field(browser, "_gameStartupPhase") == "ready");
                    Wait(() => gameFrame != null && Frame("typeof window.gameStorage") == "object");
                }

                string? Frame(string expression)
                {
                    var task = gameFrame!.ExecuteScriptAsync(expression);
                    Program.Pump(task);
                    using var value = JsonDocument.Parse(task.Result);

                    return value.RootElement.ValueKind == JsonValueKind.Null
                        ? null
                        : value.RootElement.ToString();
                }
            }
            finally
            {
                service.GetMethod("Stop")!.Invoke(null, null);
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                window.Close();
                var close = (Task)engine.GetType().GetMethod("CloseAsync")!.Invoke(engine, null)!;
                Program.Pump(close);
            }
        }

        private static void Wait(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(55);
            while (DateTime.UtcNow < deadline)
            {
                if (condition())
                    return;

                Program.Pump(Task.Delay(40));
            }

            throw new TimeoutException(
                "Save isolation fixture did not become ready.");
        }
    }
}
