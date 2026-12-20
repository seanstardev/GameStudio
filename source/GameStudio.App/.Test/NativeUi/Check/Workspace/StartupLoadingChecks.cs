using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class StartupLoadingChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "startup-loading-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var html = File.ReadAllText(Path.Combine(root, "Data", "index.html"));
            var template = File.ReadAllText(Path.Combine(root, "Data", "Template", "game-template.html"));
            var path = Path.Combine(root, "Data", "loading-fixture.html");
            File.WriteAllText(path, html);
            var browser = (Control)Program.Create("BrowserView", "Startup loading fixture");
            var owner = new Window { Content = browser, Width = 960, Height = 680, Position = new PixelPoint(-3000, 40), ShowActivated = false };
            owner.Show();

            try
            {
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 30);
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                core.Settings.IsScriptEnabled = false;
                Navigate();
                Check(Read("!document.getElementById('workspaceLoading').hidden&&document.getElementById('emptyWorkspace').hidden").GetBoolean(),
                    "Initial markup paints loading and hides the empty workspace before scripts run");
                Check(Read("getComputedStyle(document.querySelector('#workspaceLoading .apply-spinner')).animationName==='apply-spin'").GetBoolean(),
                    "First paint reuses the existing animated Studio spinner");
                Check(Read("Array.from(document.querySelectorAll('.apply-spinner')).every(s=>s.querySelector('path')?.getAttribute('stroke')==='#47d5fa'&&s.getAttribute('viewBox')==='0 0 25 25')").GetBoolean(),
                    "Shell loading uses the same scalable coloured open arc as Studio");
                using (var output = File.Create(Path.Combine(AppContext.BaseDirectory, "loading-first-paint.png")))
                    Program.Pump(core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output));
                Check(Read("document.getElementById('hostRetryBtn').textContent==='Retry'").GetBoolean(), "Startup recovery button uses the concise Retry label");
                core.Settings.IsScriptEnabled = true;

                var install = core.AddScriptToExecuteOnDocumentCreatedAsync("""
                    window.fixture={startupCount:0,sourceCount:0,emptyShown:false};
                    new MutationObserver(()=>{const n=document.getElementById('emptyWorkspace');if(n&&!n.hidden)fixture.emptyShown=true;}).observe(document,{subtree:true,childList:true,attributes:true,attributeFilter:['hidden']});
                    window.gameStudioDesktop={protocol:'gamestudio.wrapper-host/v1',request(action,options){
                      if(action==='game-startup-state')fixture.report=options;
                      if(action==='host-startup'){fixture.startupCount++;return new Promise(resolve=>fixture.startupResolve=resolve);}
                      if(action==='game-source'){fixture.sourceCount++;return new Promise(resolve=>fixture.sourceResolve=resolve);}
                      return Promise.resolve({ok:true,value:{accepted:true}});
                    }};
                    """);

                Program.Pump(install);
                Navigate();
                Until(() => Read("window.fixture?.startupCount===1").GetBoolean());
                Check(Loading(), "Hosted handshake waits behind loading rather than an empty-game prompt");
                Read("fixture.startupResolve({ok:false,error:{message:'Fixture connection failure'}});true");
                Until(() => Read("document.getElementById('emptyTitle').textContent==='Unable to connect to the host'").GetBoolean());
                Check(Read("!document.getElementById('hostRetryBtn').hidden&&document.getElementById('workspaceLoading').hidden&&document.getElementById('emptyOpenBtn').hidden").GetBoolean(),
                    "Hosted connection failure shows an error and retry without falling back to standalone");
                Check(Read("document.getElementById('hostRetryBtn').click();!document.getElementById('workspaceLoading').hidden&&document.getElementById('emptyWorkspace').hidden").GetBoolean(),
                    "Retry immediately restores loading");
                Until(() => Read("fixture.startupCount===2").GetBoolean());
                Reply("startupResolve", Configuration(false));
                Until(() => Read("fixture.sourceCount===1").GetBoolean());
                Check(Loading(), "Source discovery retains loading until the host responds");
                Read("fixture.sourceResolve({ok:false,error:{message:'Fixture source failure'}});true");
                Until(() => Read("document.getElementById('emptyTitle').textContent==='Unable to load the game'").GetBoolean());
                Check(Read("!document.getElementById('hostRetryBtn').hidden").GetBoolean(), "Source loading failure remains retryable");
                Read("document.getElementById('hostRetryBtn').click();true");
                Until(() => Read("fixture.sourceCount===2").GetBoolean());
                Reply("sourceResolve", Source(false));
                Until(() => Read("document.getElementById('emptyTitle').textContent==='No game is open'").GetBoolean());
                Check(Read("!document.getElementById('emptyWorkspace').hidden&&document.getElementById('workspaceLoading').hidden&&document.getElementById('hostRetryBtn').hidden").GetBoolean(),
                    "Hosted empty workspace appears only after an authoritative no-game response");

                Navigate();
                Until(() => Read("window.fixture?.startupCount===1").GetBoolean());
                Reply("startupResolve", Configuration(true));
                Until(() => Read("fixture.sourceCount===1").GetBoolean());
                Check(Loading(), "A host-declared game still shows loading while its bytes are pending");
                Reply("sourceResolve", Source(true));
                Until(() => Read("document.getElementById('gameModeStatus').textContent==='Authoring tools enabled'&&document.getElementById('workspaceLoading').hidden").GetBoolean());
                Check(Read("!fixture.emptyShown&&!document.getElementById('gameFrame').hidden").GetBoolean(),
                    "Known-game startup reaches readiness without ever exposing the empty-workspace card");

                File.WriteAllText(path, html.Replace("\"main.js\":", "\"missing-main.js\":", StringComparison.Ordinal));
                Navigate();
                Until(() => Read("document.getElementById('emptyTitle').textContent==='Unable to start Game Studio'").GetBoolean());
                Check(Read("document.getElementById('workspaceLoading').hidden&&!document.getElementById('hostRetryBtn').hidden").GetBoolean(),
                    "A module bootstrap failure replaces loading with an actionable retry error");
                Check(Read("fixture.report?.phase==='failed'").GetBoolean(), "Bootstrap failure reports its terminal state to the declared host");
                File.WriteAllText(path, html);
                Read("document.getElementById('hostRetryBtn').click();true");
                Until(() => Read("window.fixture?.startupCount===1").GetBoolean());
                Check(Loading(), "Bootstrap retry reloads the repaired document and starts the handshake");

                core.RemoveScriptToExecuteOnDocumentCreated(install.Result);
                Navigate();
                Until(() => Read("document.getElementById('emptyTitle').textContent==='Open a game'&&!document.getElementById('emptyWorkspace').hidden").GetBoolean());
                Check(Read("!('gameStudioDesktop' in window)&&!document.getElementById('emptyOpenBtn').hidden&&document.getElementById('openGameBtn').hidden&&!document.getElementById('localToolbar').hidden&&document.getElementById('workspaceLoading').hidden").GetBoolean(),
                    "Standalone startup confirms an empty source before showing its Open game controls");

                bool Loading()
                    => Read("!document.getElementById('workspaceLoading').hidden&&document.getElementById('emptyWorkspace').hidden").GetBoolean();

                void Reply(string name, object value)
                    => Read("fixture." + name + "(" + JsonSerializer.Serialize(new { ok = true, value }) + ");true");

                object Configuration(bool game)
                    => new
                    {
                        protocol = "gamestudio.wrapper-host/v1", hostSessionId = "fixture-host",
                        host = new { name = "Fixture", kind = "test" },
                        game = game
                            ? new { id = "fixture-game", title = "Fixture" }
                            : null,
                        modes = new { allowed = new[] { "editor", "published" }, initial = "editor" },
                        storage = new { owner = "none", access = new { data = "read-only", user = "none", settings = "none" } },
                        controls = new { reload = true, audio = true, fullscreen = "browser" },
                        audio = new { volume = 1, muted = true }, ui = new { studioWarnings = "wrapper", modeNotifications = false }
                    };

                object Source(bool game)
                    => new
                    {
                        hostSessionId = "fixture-host",
                        gameId = game
                            ? "fixture-game"
                            : null,
                        loadId = "fixture-load",
                        name = game
                            ? "Fixture"
                            : "",
                        html = game
                            ? template
                            : ""
                    };

                JsonElement Read(string expression)
                {
                    var read = core.ExecuteScriptAsync(expression);
                    Program.Pump(read);
                    using var parsed = JsonDocument.Parse(read.Result);

                    return parsed.RootElement.Clone();
                }

                void Navigate()
                {
                    var complete = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    EventHandler<CoreWebView2NavigationCompletedEventArgs> handler = (_, args) => complete.TrySetResult(args.IsSuccess);
                    core.NavigationCompleted += handler;

                    try
                    {
                        core.Navigate(new Uri(path).AbsoluteUri);
                        Program.Pump(complete.Task, 30);
                        Check(complete.Task.Result, "Private loading fixture navigation succeeds");
                    }
                    finally
                    {
                        core.NavigationCompleted -= handler;
                    }
                }
            }
            finally
            {
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                owner.Close();
                FixtureFolders.Delete(root);
            }
        }

        private static void Until(Func<bool> ready)
        {
            var clock = Stopwatch.StartNew();
            while (ready() == false)
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(20))
                    throw new TimeoutException(
                        "The private startup-loading fixture did not reach its expected state.");
                Program.Pump(Task.Delay(20));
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
