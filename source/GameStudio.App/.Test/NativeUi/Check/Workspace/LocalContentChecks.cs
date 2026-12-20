using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;
using SkiaSharp;

namespace GameStudio.App.NativeUiTests
{
    internal static class LocalContentChecks
    {
        public static void Run()
        {
            var repo = FixtureFolders.Checkout;
            var root = Path.Combine(AppContext.BaseDirectory, "local-content-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(root);
            Directory.CreateDirectory(root);
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "index.html"), Path.Combine(root, "Data", "index.html"));
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Agent", "agent-reference.txt"), Path.Combine(root, "Data", "Agent", "agent-reference.txt"));
            Directory.CreateDirectory(Path.Combine(root, "Workspace", "games", "Fixture"));
            var original = File.ReadAllBytes(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Template", "game-template.html"));
            File.WriteAllBytes(Path.Combine(root, "Workspace", "games", "Fixture", "game.html"), original);
            File.WriteAllText(Path.Combine(root, "settings.xml"), "PRIVATE-FILE-MUST-NOT-BE-SERVED");
            var content = Program.Create("StudioContent", root);
            var address = (Uri)content.GetType().GetProperty("IndexUri")!.GetValue(content)!;
            var policy = Assembly.Load("GameStudio.App").GetType("GameStudio.App.BrowserSourcePolicy")!.GetMethod("IsStudioSource")!;
            foreach (var rejected in new[]
            {
                address.AbsoluteUri.Replace("https:", "http:"),
                address.AbsoluteUri.Replace(".invalid/", ".invalid:444/"),
                address.AbsoluteUri.Replace("studio-", "other-"),
                address.AbsoluteUri.Replace("https://", "https://user@"),
                new Uri(address, "/settings.xml").AbsoluteUri,
                new Uri(address, "/games/Fixture/game.html").AbsoluteUri,
                "https://example.invalid/index.html",
                "http://127.0.0.1/index.html",
                "file:///index.html"
            })
            {
                Check((bool)policy.Invoke(null, new object[] { address, rejected })! == false,
                    "Origin policy rejects " + rejected);
            }

            var opening = (Task)Assembly.Load("GameStudio.App").GetType("GameStudio.App.NativeProjectEngine")!
                .GetMethod("OpenAsync")!.Invoke(null, new object[] { root, "Fixture", CancellationToken.None })!;

            Program.Pump(opening);
            var engine = opening.GetType().GetProperty("Result")!.GetValue(opening)!;
            using var files = (IDisposable)Program.Create("ProjectFilesProxy", root, true, "Fixture", true);
            files.GetType().GetMethod("AttachEngine")!.Invoke(files, new[] { engine });
            var browser = (Control)Program.Create("BrowserView", "local-content-" + Guid.NewGuid().ToString("N"));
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
                CoreWebView2Frame? gameFrame = null;
                core.FrameCreated += (_, args) => gameFrame = args.Frame;
                browser.GetType().GetMethod("Navigate")!.Invoke(browser, new object[] { address });
                Wait(() => Read("!!window.gameStudioShell?.canReload()") == "true");
                Check(core.Source == address.AbsoluteUri && address.Scheme == "https" && address.IsLoopback == false,
                    "Actual WebView2 starts the native wrapper on its private HTTPS origin without localhost");
                Check(Read("typeof gameStudioDesktop.request") == "\"function\"", "Trusted wrapper receives the native bridge");
                Wait(() => (string)Program.Field(browser, "_gameStartupPhase") == "ready");
                var capture = (Task<byte[]>)browser.GetType().GetMethod("CaptureScreenshotAsync")!.Invoke(browser, null)!;
                Program.Pump(capture);
                var snapshot = Path.Combine(root, "Workspace", "games", "Fixture", "snap.png");
                Check(File.ReadAllBytes(snapshot).SequenceEqual(capture.Result), "Actual upload screenshot capture saves exact snap.png bytes in its owning game");
                Check(File.ReadAllBytes(Path.Combine(root, "Workspace", "games", "Fixture", "game.html")).SequenceEqual(original),
                    "Screenshot capture does not change the game or enter undo history");
                Exception? previewFailure = null;
                var previewWarning = "";
                browser.GetType().GetEvent("DiagnosticErrorEvt")!.AddEventHandler(browser, new Action<Exception>(error => previewFailure = error));
                browser.GetType().GetEvent("WarningEvt")!.AddEventHandler(browser, new Action<string>(message => previewWarning = message));

                using (var locked = new FileStream(snapshot, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    var retained = (Task<byte[]>)browser.GetType().GetMethod("CaptureScreenshotAsync")!.Invoke(browser, null)!;
                    Program.Pump(retained);
                    Check(retained.Result.Length > 24 && previewFailure is IOException && previewWarning.Contains("could not be saved", StringComparison.Ordinal),
                        "Preview write failure preserves the upload screenshot and reports its exact exception plus a warning");
                }

                Check(File.ReadAllBytes(snapshot).SequenceEqual(capture.Result), "A locked preview remains intact after a failed replacement");
                VerifyGameOnlyCapture();

                var requested = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
                {
                    expression = "Promise.all([fetch('/settings.xml').then(r=>r.status),fetch('/games/Fixture/game.html').then(r=>r.status),fetch('/index.html',{method:'POST'}).then(r=>r.status)])",
                    awaitPromise = true, returnByValue = true
                }));

                Program.Pump(requested);
                Check(requested.Result.Contains("404,404,405", StringComparison.Ordinal), "Private files and mutation methods are denied by the exact local route");

                Wait(() => gameFrame != null && Frame("typeof window.gameStorage") == "object");
                var test = "(async()=>{const s=await gameStorage.ready();const saved=await s.save('user','fixture-slot',{value:42},{expectedRevision:null});const read=await s.read('user','fixture-slot');document.body.dataset.nativeSave=String(read.payload.value);document.body.dataset.nativeBridge=typeof gameStudioDesktop})().catch(e=>document.body.dataset.nativeSave='ERROR:'+e.message)";
                Frame(test);
                Wait(() =>
                {
                    var value = Frame("document.body.dataset.nativeSave");
                    if (value?.StartsWith("ERROR:", StringComparison.Ordinal) == true)
                        throw new InvalidOperationException(value);

                    return value == "42";
                });
                Check(Frame("document.body.dataset.nativeBridge") == "undefined", "Game iframe has storage transport but no native desktop bridge");
                Check(File.Exists(Path.Combine(root, "Workspace", "games", "Fixture", "user", "fixture-slot.json")), "Game SDK save reaches real private disk storage");
                Check(File.ReadAllBytes(Path.Combine(root, "Workspace", "games", "Fixture", "game.html")).SequenceEqual(original), "Private save leaves the authoritative game unchanged");

                Frame("(async()=>{const s=await gameStorage.ready();const d=await s.openDataDocument('fixture-layout',{defaults:{value:0}});await d.edit(p=>({...p,value:7}));await d.save();document.body.dataset.authoredSave='saved'})().catch(e=>document.body.dataset.authoredSave='ERROR:'+e.message)");
                Wait(() => Frame("document.body.dataset.authoredSave") == "saved");
                var savedContainer = ContainerCodec.Read(File.ReadAllText(Path.Combine(root, "Workspace", "games", "Fixture", "game.html")));
                var savedData = savedContainer.Resources.Single(resource => resource.Path == "data/fixture-layout.json");
                using var savedPayload = JsonDocument.Parse(savedData.Text);

                Check(savedPayload.RootElement.GetProperty("value").GetInt32() == 7,
                    "Authored save reaches the embedded game/history commit path without replacing the frame");
                Check(Directory.GetFiles(Path.Combine(root, "Workspace", "games", "Fixture", "state/applied"), "*.xml").Length == 1,
                    "The authored save produces one durable history journal");

                var navigation = new TaskCompletionSource();
                core.NavigationCompleted += (_, _) => navigation.TrySetResult();
                File.AppendAllText(Path.Combine(root, "Data", "index.html"), "\n<script>document.documentElement.dataset.localReload='fresh'</script>");
                core.Reload();
                Program.Pump(navigation.Task);
                Wait(() => Read("!!window.gameStudioShell?.canReload()") == "true");
                Check(Read("typeof gameStudioDesktop.request") == "\"function\"", "Reload preserves hosted startup and bridge installation");
                Check(Read("document.documentElement.dataset.localReload") == "\"fresh\"", "Reload rereads the local wrapper instead of cached bytes");
                Wait(() => (string)Program.Field(browser, "_gameStartupPhase") == "ready");
                Frame("gameHost.fail(new Error('Fixture repairable startup failure'));true");
                Wait(() => (string)Program.Field(browser, "_gameStartupPhase") == "failed");
                Read("window.gameStudioShell={...window.gameStudioShell,beginEngineChange:async()=>{throw new Error('Fixture broken preview presentation');}};true");
                var repairId = "diff-" + Guid.NewGuid().ToString("N");
                const string repairPatch = "*** Begin Patch\n*** Add File: host/failed-preview-repair.js\n+export const repaired = true;\n*** End Patch\n";

                var validatingRepair = (Task)browser.GetType().GetMethod("ValidateDiffAsync")!
                    .Invoke(browser, new object[] { repairId, repairPatch, CancellationToken.None })!;

                Program.Pump(validatingRepair, 20);

                var applyingRepair = (Task)browser.GetType().GetMethod("ApplyDiffAsync")!
                    .Invoke(browser, new object[] { repairId, repairPatch, "Fixture" })!;

                Program.Pump(applyingRepair, 20);
                var repaired = ContainerCodec.Read(File.ReadAllText(Path.Combine(root, "Workspace", "games", "Fixture", "game.html")));
                Check(repaired.Resources.Any(resource => resource.Path == "host/failed-preview-repair.js")
                    && Directory.GetFiles(Path.Combine(root, "Workspace", "games", "Fixture", "state/applied"), "*.xml").Length == 2,
                    "A capturable failed game still commits source repairs without waiting for broken preview presentation");
                Program.Pump((Task)browser.GetType().GetProperty("ProjectRefresh")!.GetValue(browser)!, 20);

                Console.WriteLine("PASS Local-content startup, exact routes, bridge isolation, private save and reload.");

                void VerifyGameOnlyCapture()
                {
                    Wait(() => gameFrame != null && Frame("typeof window.gameStorage") == "object");
                    Frame("document.documentElement.style.background='#19b34b';document.body.style.margin='0';"
                        + "document.body.innerHTML='<div style=\"position:fixed;inset:0;background:#19b34b\"></div>';true");
                    Read("const captureStyle=document.createElement('style');captureStyle.id='captureProbe';"
                        + "captureStyle.textContent='.mode-controls{min-height:110px!important;background:#ff0022!important}';document.head.append(captureStyle);"
                        + "const captureFooter=document.createElement('div');captureFooter.id='captureFooter';"
                        + "captureFooter.style.cssText='flex:none;height:70px;background:#ff0022';document.body.append(captureFooter);true");

                    try
                    {
                        foreach (var width in new[] { 1000, 520 })
                        foreach (var zoom in new[] { 1d, 1.25, 0.8 })
                        {
                            window.Width = width;
                            controller.ZoomFactor = zoom;
                            Program.Pump(Task.Delay(160));
                            var taking = (Task<byte[]>)browser.GetType().GetMethod("CaptureScreenshotAsync")!.Invoke(browser, null)!;
                            Program.Pump(taking);
                            GamePixels(taking.Result);
                            File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "game-only-" + width + "-" + zoom.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".png"), taking.Result);
                            Check(File.ReadAllBytes(snapshot).SequenceEqual(taking.Result), "The cropped bytes are also the stored project preview");
                        }
                        var saved = (Task)browser.GetType().GetMethod("CaptureSavedSnapshotAsync")!.Invoke(browser, null)!;
                        Program.Pump(saved);
                        GamePixels(File.ReadAllBytes(snapshot));
                        Check(true, "Snap dropdown capture uses the same game-only crop as request screenshots");
                        Read("document.getElementById('gameFrame').style.display='none';true");
                        var hidden = (Task<byte[]>)browser.GetType().GetMethod("CaptureScreenshotAsync")!.Invoke(browser, null)!;

                        try
                        {
                            Program.Pump(hidden);
                            throw new InvalidOperationException("A hidden game fell back to capturing the wrapper.");
                        }
                        catch (InvalidOperationException error) when (error.Message.Contains("not visible", StringComparison.Ordinal))
                        {
                            Check(true, "Missing/hidden game bounds refuse capture instead of falling back to shell pixels");
                        }
                    }
                    finally
                    {
                        Read("document.getElementById('captureProbe')?.remove();document.getElementById('captureFooter')?.remove();document.getElementById('gameFrame').style.display='';true");
                        controller.ZoomFactor = 1;
                        window.Width = 1000;
                    }

                    Frame("document.documentElement.style.background='#5a1730';document.body.style.margin='0';"
                        + "document.body.innerHTML='<main style=\"position:fixed;inset:0;background:#5a1730;color:white;display:grid;place-content:center\"><h1>GAME STARTUP FAILED</h1><p>Fixture shader compilation error</p></main>';"
                        + "gameHost.fail(new Error('Fixture shader compilation error'));true");
                    Wait(() => (string)Program.Field(browser, "_gameStartupPhase") == "failed");
                    Check((bool)browser.GetType().GetProperty("CanCaptureGameScreenshot")!.GetValue(browser)!,
                        "A real lifecycle failure keeps screenshot admission for the visible responsive error screen");

                    var failedSnapshot = (Task)browser.GetType().GetMethod("CaptureSavedSnapshotAsync")!.Invoke(browser, null)!;
                    Program.Pump(failedSnapshot);
                    var failedPng = File.ReadAllBytes(snapshot);
                    File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "failed-game-snapshot.png"), failedPng);

                    using (var failedImage = SKBitmap.Decode(failedPng))
                    {
                        var background = new SKColor(90, 23, 48);
                        Check(failedImage.GetPixel(0, 0) == background
                            && failedImage.GetPixel(failedImage.Width - 1, failedImage.Height - 1) == background
                            && failedImage.Pixels.Count(pixel => pixel.Red > 220 && pixel.Green > 220 && pixel.Blue > 220) > 50,
                            "Snap captures the visible game error message and excludes wrapper controls");
                    }

                    var optional = (Task<byte[]?>)browser.GetType().GetMethod("CaptureOptionalScreenshotAsync")!.Invoke(browser, null)!;
                    Program.Pump(optional);
                    Check(optional.Result is { Length: > 24 }, "Screenshot-enabled repair prompts also capture the failed game");
                    foreach (var guard in new[] { "_previewUnresponsive", "_previewStopped", "_previewStopping", "_controllerFailed" })
                    {
                        Program.Set(browser, guard, true);
                        Check((bool)browser.GetType().GetProperty("CanCaptureGameScreenshot")!.GetValue(browser)! == false,
                            "Failed-game capture still honours " + guard);
                        Program.Set(browser, guard, false);
                    }
                    Check(File.ReadAllBytes(Path.Combine(root, "Workspace", "games", "Fixture", "game.html")).SequenceEqual(original),
                        "Failed-game snapshots leave source and history unchanged");

                    void GamePixels(byte[] png)
                    {
                        using var image = SKBitmap.Decode(png);
                        Check(image != null && image.Width > 100 && image.Height > 100, "Game-only capture retains a useful PNG size");
                        var green = new SKColor(25, 179, 75);
                        foreach (var y in new[] { 0, 1, image!.Height / 2, image.Height - 2, image.Height - 1 })
                        foreach (var x in new[] { 0, 1, image.Width / 2, image.Width - 2, image.Width - 1 })
                        {
                            if (image.GetPixel(x, y) != green)
                                throw new InvalidOperationException("A game screenshot contains shell pixels at " + x + "," + y + ".");
                        }
                        Check(true, "Game screenshot excludes contrasting shell header/footer at every checked edge and centre");
                    }
                }

                string Read(string expression)
                {
                    var task = core.ExecuteScriptAsync(expression);
                    Program.Pump(task);

                    return task.Result;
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
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                window.Close();
                var close = (Task)engine.GetType().GetMethod("CloseAsync")!.Invoke(engine, null)!;
                Program.Pump(close);
            }
        }

        private static void Wait(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(25);
            while (DateTime.UtcNow < deadline)
            {
                if (condition())
                    return;

                Program.Pump(Task.Delay(40));
            }

            throw new TimeoutException(
                "Local content fixture did not become ready.");
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
