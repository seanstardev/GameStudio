using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class GameBoundsChecks
    {
        public static void Run()
        {
            StartupLoadingChecks.Run();
            var root = Path.Combine(AppContext.BaseDirectory, "game-bounds-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var workspace = new GameStudio.Engine.ProjectWorkspace(Path.Combine(root, "Workspace"));
            var template = File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"));
            Program.Pump(workspace.CreateAsync("Fixture", template));
            var files = Program.Create("ProjectFilesProxy", root, true, "Fixture", true);
            var engineType = files.GetType().Assembly.GetType("GameStudio.App.NativeProjectEngine")!;
            var opening = (Task)engineType.GetMethod("OpenAsync")!.Invoke(null, new object[] { root, "Fixture", CancellationToken.None })!;
            Program.Pump(opening, 45);
            Call(files, "AttachEngine", opening.GetType().GetProperty("Result")!.GetValue(opening)!);
            var browser = (Control)Program.Create("BrowserView", "Studio");
            using var modeChecks = new GameModeChecks(browser);
            var content = Program.Create("StudioContent", root);
            using var gate = new SemaphoreSlim(1, 1);
            Call(browser, "EnableProjectBridge", files, content, gate);
            var window = new Window { Width = 1400, Height = 760, Content = browser, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            window.Show();

            try
            {
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 30);
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                CoreWebView2Frame? gameFrame = null;
                core.FrameCreated += (_, args) => gameFrame = args.Frame;
                Call(browser, "Navigate", content.GetType().GetProperty("IndexUri")!.GetValue(content)!);
                Wait(() => Top("document.getElementById('gameModeStatus')?.textContent==='Authoring tools enabled'").GetBoolean());
                Wait(() => gameFrame != null);
                Wait(() => Child("!!document.querySelector('.creation-state')").GetBoolean());
                Check(Child("document.querySelector('h1').textContent==='Ready to create'&&document.querySelector('.creation-description').textContent==='Your game will appear here.'").GetBoolean(),
                    "Starter presents neutral creation copy for both blank and prototype projects");
                Check(Child("!document.querySelector('.creation-guidance') && !document.body.innerText.includes('Request changes')").GetBoolean(),
                    "Starter copy makes no assumptions about the host controls");
                Check(Child("document.querySelector('.creation-mark path').getAttribute('d')").GetString()
                    == (string)browser.GetType().Assembly.GetType("GameStudio.App.StudioIcons")!.GetField("CreateGame")!.GetRawConstantValue()!,
                    "Template creation motif retains the shared SVG geometry");

                var original = File.ReadAllBytes(Path.Combine(root, "Workspace", "games", "Fixture", "game.html"));
                foreach (var id in new[] { "gameMuteBtn", "publishedModeBtn", "editorModeBtn" })
                {
                    Top("(()=>{const b=document.getElementById('" + id + "');b.focus();b.click();return true;})()");
                    Check(Top("document.activeElement===document.getElementById('gameFrame')").GetBoolean(),
                        id + ": activation immediately returns focus to the game");
                    Wait(() => Top("!document.querySelector('#gameModeChoices button:disabled')").GetBoolean());
                    Check(Top("document.getElementById('gameModeStatus').hidden").GetBoolean(),
                        id + ": routine confirmed-mode text stays hidden");
                }
                Top("(()=>{const input=document.createElement('input');input.id='fixtureInput';document.body.append(input);document.getElementById('publishedModeBtn').click();input.focus();return true;})()");
                Wait(() => Top("document.getElementById('publishedModeBtn').getAttribute('aria-checked')==='true'").GetBoolean());
                Check(Top("document.activeElement.id==='fixtureInput'").GetBoolean(), "Late mode confirmation does not steal focus from another input");
                Top("document.getElementById('fixtureInput').remove();document.getElementById('editorModeBtn').click();true");
                Wait(() => Top("document.getElementById('editorModeBtn').getAttribute('aria-checked')==='true'").GetBoolean());
                Child("window.fixtureKeys=[];addEventListener('keydown',event=>fixtureKeys.push(event.key));true");
                Program.Pump(core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"keyDown\",\"key\":\"ArrowLeft\",\"code\":\"ArrowLeft\",\"windowsVirtualKeyCode\":37}"));
                Program.Pump(core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"keyUp\",\"key\":\"ArrowLeft\",\"code\":\"ArrowLeft\",\"windowsVirtualKeyCode\":37}"));
                Check(Child("fixtureKeys.includes('ArrowLeft')").GetBoolean(), "Keyboard input reaches the sandboxed game after toolbar activation");
                Top("(()=>{const s=document.getElementById('gameVolume');s.focus();s.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowLeft',bubbles:true}));return true;})()");
                Check(Top("document.activeElement===document.getElementById('gameVolume')").GetBoolean(), "Keyboard volume adjustment retains slider focus");
                Top("document.getElementById('gameVolume').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}));true");
                Check(Top("document.activeElement===document.getElementById('gameFrame')").GetBoolean(), "Enter returns from the keyboard volume slider to the game");
                var speaker = Top("(()=>{const r=document.getElementById('gameMuteBtn').getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()");
                Program.Pump(core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new
                {
                    type = "mouseMoved", x = speaker.GetProperty("x").GetDouble(), y = speaker.GetProperty("y").GetDouble()
                })));
                Check(Top("getComputedStyle(document.getElementById('gameVolume')).opacity === '1'").GetBoolean(), "Hovering the speaker reveals game volume");
                var point = Top("(()=>{const r=document.querySelector('#gameVolume svg').getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()");
                var x = point.GetProperty("x").GetDouble();
                var y = point.GetProperty("y").GetDouble();
                Program.Pump(core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new { type = "mouseMoved", x, y })));
                Program.Pump(core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new { type = "mousePressed", x, y, button = "left", clickCount = 1 })));
                Program.Pump(core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new { type = "mouseReleased", x, y, button = "left", clickCount = 1 })));
                Check(Top("document.activeElement===document.getElementById('gameFrame')").GetBoolean(), "Releasing a pointer volume adjustment returns game focus");
                Top("window.fixtureOldFrame=document.getElementById('gameFrame').srcdoc;document.getElementById('gameReloadBtn').focus();document.getElementById('gameReloadBtn').click();true");
                Check(Top("document.activeElement===document.getElementById('gameFrame')").GetBoolean(), "Reload immediately returns focus to the game");
                Wait(() => Top("document.getElementById('gameFrame').srcdoc!==window.fixtureOldFrame&&document.getElementById('gameModeStatus').textContent==='Authoring tools enabled'").GetBoolean());
                Check(Top("document.activeElement===document.getElementById('gameFrame')").GetBoolean(), "Replacement iframe retains game focus after reload completes");
                modeChecks.CheckNoWarnings("Reload");
                Check(original.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(root, "Workspace", "games", "Fixture", "game.html"))),
                    "Playback and focus controls leave saved game bytes unchanged");

                foreach (var mode in new[] { "editor", "published" })
                {
                    Top("document.getElementById('" + mode + "ModeBtn').click();true");
                    Wait(() => Child("document.documentElement.dataset.gameMode==='" + mode + "'").GetBoolean());
                    foreach (var pane in new[] { (Name: "wide", Width: 1400, Height: 760), (Name: "narrow", Width: 420, Height: 760),
                        (Name: "short", Width: 1100, Height: 320), (Name: "small", Width: 320, Height: 300) })
                    {
                        window.Width = pane.Width;
                        window.Height = pane.Height;
                        Program.Pump(Task.Delay(180));
                        var wrapper = Top("(()=>{const f=document.getElementById('gameFrame').getBoundingClientRect();return {width:innerWidth,height:innerHeight,right:f.right,bottom:f.bottom,scrollWidth:document.documentElement.scrollWidth,scrollHeight:document.documentElement.scrollHeight}})()");
                        Check(wrapper.GetProperty("right").GetDouble() <= wrapper.GetProperty("width").GetDouble() + 1
                            && wrapper.GetProperty("bottom").GetDouble() <= wrapper.GetProperty("height").GetDouble() + 1
                            && wrapper.GetProperty("scrollWidth").GetDouble() <= wrapper.GetProperty("width").GetDouble() + 1
                            && wrapper.GetProperty("scrollHeight").GetDouble() <= wrapper.GetProperty("height").GetDouble() + 1,
                            mode + " " + pane.Name + ": iframe stays inside the wrapper without outer scrolling");
                        var game = Child("(()=>{const c=document.querySelector('.creation-state').getBoundingClientRect();return {width:innerWidth,height:innerHeight,left:c.left,top:c.top,right:c.right,bottom:c.bottom,scrollWidth:document.documentElement.scrollWidth,scrollHeight:document.documentElement.scrollHeight}})()");
                        Check(game.GetProperty("left").GetDouble() >= 0 && game.GetProperty("top").GetDouble() >= 0
                            && game.GetProperty("right").GetDouble() <= game.GetProperty("width").GetDouble() + 1
                            && game.GetProperty("bottom").GetDouble() <= game.GetProperty("height").GetDouble() + 1
                            && game.GetProperty("scrollWidth").GetDouble() <= game.GetProperty("width").GetDouble() + 1
                            && game.GetProperty("scrollHeight").GetDouble() <= game.GetProperty("height").GetDouble() + 1,
                            mode + " " + pane.Name + ": creation content fits both axes without clipping or scrolling");
                        Check(Child("!document.querySelector('.creation-guidance')").GetBoolean(),
                            mode + " " + pane.Name + ": host-specific guidance stays absent");
                        using var image = new MemoryStream();
                        Program.Pump(core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image));
                        File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "bounds-" + mode + "-" + pane.Name + ".png"), image.ToArray());
                    }
                }

                Child("document.body.style.minWidth='5000px';document.body.style.minHeight='5000px';true");
                Check(Top("document.documentElement.scrollWidth<=innerWidth && document.documentElement.scrollHeight<=innerHeight").GetBoolean(),
                    "Oversized game-owned content cannot expand the outer index viewport");

                modeChecks.CheckNoWarnings("Mode switching and viewport changes");
                modeChecks.VerifyProtocol(core);
                core.NavigateToString(System.Text.Encoding.UTF8.GetString(template));
                Wait(() => Top("document.documentElement.dataset.gameMode==='published'&&!!document.querySelector('.creation-state')").GetBoolean());
                Check(Top("!document.querySelector('[data-authoring],.creation-guidance') && !document.body.innerText.includes('Request changes')").GetBoolean(),
                    "Direct standalone template opens Published without referring to native Create game controls");
                using (var standaloneImage = new MemoryStream())
                {
                    Program.Pump(core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, standaloneImage));
                    File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "template-standalone.png"), standaloneImage.ToArray());
                }


                JsonElement Top(string expression)
                {
                    var read = core.ExecuteScriptAsync(expression);
                    Program.Pump(read);
                    using var parsed = JsonDocument.Parse(read.Result);

                    return parsed.RootElement.Clone();
                }

                JsonElement Child(string expression)
                {
                    var read = gameFrame!.ExecuteScriptAsync(expression);
                    Program.Pump(read);
                    using var parsed = JsonDocument.Parse(read.Result);

                    return parsed.RootElement.Clone();
                }
            }
            finally
            {
                Call(browser, "CloseBrowser");
                window.Close();
                ((IDisposable)files).Dispose();
                Program.Pump((Task)files.GetType().GetProperty("EngineCompletion")!.GetValue(files)!, 30);
                FixtureFolders.Delete(root);
            }
        }

        private static object? Call(object owner, string method, params object?[] arguments)
            => owner.GetType().GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, arguments);

        private static void Wait(Func<bool> ready)
        {
            var clock = Stopwatch.StartNew();
            while (ready() == false)
            {
                if (clock.Elapsed.TotalSeconds > 45)
                    throw new TimeoutException("The private game bounds fixture did not become ready.");
                Program.Pump(Task.Delay(30));
            }
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
