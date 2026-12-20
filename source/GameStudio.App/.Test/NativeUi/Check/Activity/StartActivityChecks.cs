using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class StartActivityChecks
    {
        public static void Run()
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "manual-activity-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "game.html"), "<!doctype html><title>Private fixture</title>");
            var files = Program.Create("ProjectFilesProxy", folder, false);
            Program.Set(files, "_connected", true);
            Call(files, "PublishState");
            var project = Program.Create("ProjectSessionView", files);
            var store = Program.Create("AgentCatalogStore", Path.Combine(folder, "Workspace"));

            var agent = Program.Create("AgentDefinitionDto", "fixture", "Fixture", "favicon", "https://manual-activity.invalid/chat", "Offline fixture", false, "", Array.Empty<string>());

            var otherAgent = Program.Create("AgentDefinitionDto", "other", "Other", "favicon", "https://manual-activity.invalid/other", "Offline fixture", false, "", Array.Empty<string>());

            var agents = Array.CreateInstance(agent.GetType(), 2);
            agents.SetValue(agent, 0);
            agents.SetValue(otherAgent, 1);
            Call(store, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            var main = (Window)Program.Create("MainWindowView");
            var bar = (Control)Program.Field(main, "_postingBar");
            var providers = (Control)Program.Create("AiBrowserTabsView", bar, store, Program.Create("AppSettings", Path.Combine(folder, "Workspace")));
            var browser = (Control)providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers)!;
            var window = new Window { Width = 960, Height = 560, Content = providers, Position = new PixelPoint(-2900, 40), ShowActivated = false };
            Program.Set(main, "_providers", providers);
            Program.Set(main, "_activeProject", project);
            Program.Set(main, "_projectFiles", files);
            Program.Set(main, "_studio", project.GetType().GetProperty("Browser")!.GetValue(project)!);
            Program.Set(main, "_ai", browser);
            Program.Set(main, "_log", Program.Create("AppLog", folder));
            ((IList)Program.Field(main, "_projects")).Add(project);
            var input = (TextBox)project.GetType().GetProperty("Prompt")!.GetValue(project)!;
            var button = (Button)Program.Field(bar, "_startActivity");
            // Exercise the optional manual action even when the production switch hides it.
            button.IsVisible = true;
            var changeRequest = (Button)Program.Field(bar, "_project");
            var requests = (IDictionary)project.GetType().GetProperty("Requests")!.GetValue(project)!;
            var imports = (IDictionary)Program.Field(main, "_imports");
            var model = project.GetType().GetProperty("Activities")!.GetValue(project)!;
            window.Show();

            try
            {
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 30);
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                core.AddWebResourceRequestedFilter("https://manual-activity.invalid/*", CoreWebView2WebResourceContext.All);

                core.WebResourceRequested += (_, args) =>
                {
                    const string html = "<!doctype html><textarea id='editor'>Existing chat draft</textarea><script>window.sent=0;window.drops=0;document.addEventListener('drop',()=>drops++);</script>";
                    args.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), 200, "OK", "Content-Type: text/html; charset=utf-8");
                };

                Call(browser, "Navigate", new Uri("https://manual-activity.invalid/chat"));
                Until(() => Read("!!document.querySelector('#editor')") == "true");
                Read("const fragment=document.createDocumentFragment();for(let i=0;i<6000;i++)fragment.append(document.createElement('div'));document.body.prepend(fragment);document.querySelector('#editor').blur();window.composerTicks=0;window.composerTimer=setInterval(()=>composerTicks++,0)");
                Program.Pump((Task)Call(browser, "FindPostTargetAsync")!, 30);
                Check(int.Parse(Read("clearInterval(composerTimer);composerTicks"), System.Globalization.CultureInfo.InvariantCulture) > 0,
                    "Real Chromium keeps processing page timers while input detection searches a large DOM asynchronously");
                var uid = (string)Call(files, "ListenerId", "fixture")!;
                var raw = "GAMESTUDIO_DIFF_BEGIN:" + uid + "\n*** Begin Patch\n*** Add File: new.js\n+const x=1;\n*** End Patch\nGAMESTUDIO_DIFF_END:" + uid;
                Read("document.body.insertAdjacentHTML('beforeend','<pre id=old></pre>');document.querySelector('#old').textContent=" + JsonSerializer.Serialize(raw));
                Call(main, "UpdatePostControls");
                Check(button.IsEnabled, "Manual start is available without an upload or prompt requirement");
                var group = (Control)bar.GetType().GetProperty("ResourcePicker")!.GetValue(bar)!;
                var toolsRight = group.TranslatePoint(new Point(group.Bounds.Width, 0), bar)!.Value.X;
                var buttonLeft = button.TranslatePoint(default, bar)!.Value.X;
                Check(Math.Abs(buttonLeft - toolsRight - 8) <= 1, "The optional activity button follows Resource with an eight-pixel gap");
                Check(button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any(path => path.Fill == Avalonia.Media.Brushes.IndianRed),
                    "Start activity uses a filled red recording-circle vector");
                var settings = (Control)Program.Field(providers, "_settings");
                var fullscreen = (Control)Program.Field(providers, "_browserFullscreen");
                Check(Math.Abs(settings.TranslatePoint(new Point(0, settings.Bounds.Height / 2), providers)!.Value.Y
                    - fullscreen.TranslatePoint(new Point(0, fullscreen.Bounds.Height / 2), providers)!.Value.Y) < 1
                    && settings.TranslatePoint(default, providers)!.Value.X < fullscreen.TranslatePoint(default, providers)!.Value.X,
                    "Settings and Fullscreen are vertically centered on opposite sides of the agent buttons");
                input.Text = "Unposted draft must remain";
                Call(main, "UpdatePostControls");
                Check(changeRequest.IsEnabled, "A draft enables Request changes for an idle agent");
                Start();
                Check(changeRequest.IsEnabled == false, "An actual agent activity disables Request changes");
                Check(requests.Count == 1 && button.IsEnabled == false, "Start creates exactly one listener and disables the current pair button");
                Call(providers, "RestoreSelection", "other");
                Program.Set(main, "_ai", providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers)!);
                Call(main, "UpdatePostControls");
                Check(button.IsEnabled && changeRequest.IsEnabled, "A different agent remains eligible while this game's first agent is listening");
                Call(providers, "RestoreSelection", "fixture");
                Program.Set(main, "_ai", browser);
                Call(main, "UpdatePostControls");
                Check(button.IsEnabled == false, "Returning to the busy pair restores its disabled state");
                var first = requests.Values.Cast<object>().Single();
                var packet = first.GetType().GetProperty("Packet")!.GetValue(first)!;
                var firstId = (string)packet.GetType().GetProperty("ActivityId")!.GetValue(packet)!;
                Check((string)packet.GetType().GetProperty("DiffId")!.GetValue(packet)! == uid, "Manual start uses the persisted game-agent UID");
                var candidates = (Task)Call(browser, "ReadDiffCandidatesAsync", uid, System.Threading.CancellationToken.None)!;
                Program.Pump(candidates);
                Check(((IEnumerable)candidates.GetType().GetProperty("Result")!.GetValue(candidates)!).Cast<object>().Any() == false,
                    "A fresh manual start snapshots and excludes an already displayed patch");
                Start();
                Check(requests.Count == 1, "Repeated invocation while busy cannot create a duplicate listener");
                var draft = (TextBox)project.GetType().GetProperty("Prompt")!.GetValue(project)!;
                Check(Read("document.querySelector('#editor').value") == "\"Existing chat draft\"" && Read("window.sent+window.drops") == "0"
                    && draft.Text == "Unposted draft must remain", "Manual start changes neither browser input nor Studio draft, uploads nothing and never sends");
                Action(firstId, "Cancel");
                Check(Rows().Any() == false, "X immediately cancels and removes the running activity card");
                Program.Pump((Task)first.GetType().GetProperty("Completion")!.GetValue(first)!);
                Call(main, "UpdatePostControls");
                Check(button.IsEnabled, "Cancellation re-enables Start activity");
                Check(requests.Count == 0 && imports.Count == 0 && ((IDictionary)Program.Field(main, "_packets")).Count == 0
                    && ((IDictionary)Program.Field(main, "_requestOwners")).Count == 0,
                    "X discards every activity request/packet/import owner instead of keeping a restartable activity");
                Start();
                Check(requests.Count == 1 && Rows().Count() == 1, "Start creates a fresh task after the old activity is discarded");
                var latest = requests.Values.Cast<object>().Single();
                var latestPacket = latest.GetType().GetProperty("Packet")!.GetValue(latest)!;
                Check((string)latestPacket.GetType().GetProperty("DiffId")!.GetValue(latestPacket)! == uid
                    && (string)latestPacket.GetType().GetProperty("ActivityId")!.GetValue(latestPacket)! != firstId,
                    "A fresh task retains only the stable route, not the old activity identity");
                var lastRead = browser.GetType().GetProperty("LastDiffRead")!.GetValue(browser)!;
                var metadata = (string)lastRead.GetType().GetProperty("Metadata")!.GetValue(lastRead)!;
                Check(JsonDocument.Parse(metadata).RootElement.GetProperty("snapshotPhase").GetString() == "initial",
                    "Starting after X completes a new snapshot instead of recovering a canceled task");
                Program.Set(main, "_ai", null!);
                Call(main, "UpdatePostControls");
                Check(button.IsEnabled == false, "No selected agent disables manual start");
                using var image = new RenderTargetBitmap(new PixelSize(960, 560));
                image.Render(providers);
                image.Save(Path.Combine(AppContext.BaseDirectory, "start-activity.png"));
                Console.WriteLine("PASS Manual activity admission, stable UID, fresh snapshot, complete discard, async composer and right-side recording controls.");

                string Read(string script)
                {
                    var task = core.ExecuteScriptAsync(script);
                    Program.Pump(task);

                    return task.Result;
                }
            }
            finally
            {
                foreach (var session in imports.Values.Cast<object>().ToArray())
                    Call(session, "Cancel");
                foreach (var request in requests.Values.Cast<object>().ToArray())
                    Program.Pump((Task)request.GetType().GetProperty("Completion")!.GetValue(request)!);
                foreach (IDisposable session in imports.Values)
                    session.Dispose();
                Call(providers, "CloseBrowsers");
                ((IDisposable)Program.Field(main, "_clipboard")).Dispose();
                ((IDisposable)Program.Field(main, "_applicationCover")).Dispose();
                ((IDisposable)project.GetType().GetProperty("ActivityPane")!.GetValue(project)!).Dispose();
                ((IDisposable)project.GetType().GetProperty("Inventory")!.GetValue(project)!).Dispose();
                ((IDisposable)files).Dispose();
                window.Close();
            }

            void Start()
            {
                var task = (Task)Call(main, "StartActivityAsync")!;
                Program.Pump(task, 30);
            }

            void Action(string id, string name)
            {
                var type = main.GetType().Assembly.GetType("GameStudio.App.ActivityActionEnum")!;
                var command = Program.Create("ActivityActionRequestDto", project.GetType().GetProperty("Id")!.GetValue(project)!, id, Enum.Parse(type, name), null!);
                Program.Pump((Task)Call(main, "HandleActivityActionAsync", command)!);
            }

            System.Collections.Generic.IEnumerable<object> Rows()
                => ((IEnumerable)Call(model, "Snapshot")!).Cast<object>();
        }

        private static object? Call(object owner, string method, params object[] args)
            => owner.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(owner, args);

        private static void Until(Func<bool> ready)
        {
            var timer = Stopwatch.StartNew();
            while (ready() == false && timer.ElapsedMilliseconds < 15000)
                Program.Pump(Task.Delay(25));
            Check(ready(), "Offline browser fixture loads");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
