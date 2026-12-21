using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class BrokenGameRepairChecks
    {
        internal static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "broken-repair-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var source = FixtureFolders.StartupGame(root, stall: true);
            var original = File.ReadAllBytes(source);
            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));
            Program.Pump(workspace.CreateAsync("Broken", original));
            // Creation assigns a fresh game UID, so compare each game with its own baseline.
            var copy = Path.Combine(root, "Workspace", "games", "Broken", "game.html");
            var created = File.ReadAllBytes(copy);
            Program.Pump(workspace.CreateAsync("Healthy", File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"))));
            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            Call(settings, "SaveOpenGames", root, new[] { "Broken", "Healthy" }, "Broken");
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));

            var agent = Program.Create("AgentDefinitionDto", "fixture", "Repair fixture", "favicon",
                "https://broken-repair.invalid/chat", "Private offline fixture", false, "", Array.Empty<string>());

            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            Call(catalog, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            var main = (Window)Program.Create("MainWindowView");
            Program.Set(main, "_settings", settings);
            Program.Set(main, "_agentCatalog", catalog);
            main.Position = new PixelPoint(-3000, 30);
            main.ShowActivated = false;
            var suspension = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                main.Show();
                Program.Pump((Task)Program.Field(main, "_startupTask"), 60);
                var projects = ((IList)Program.Field(main, "_projects")).Cast<object>().ToArray();
                var broken = projects.Single(item => (string)Property(item, "Name") == "Broken");
                var healthy = projects.Single(item => (string)Property(item, "Name") == "Healthy");
                var preview = Property(broken, "Browser");
                var ai = Program.Field(main, "_ai");
                Check(ReferenceEquals(Program.Field(main, "_activeProject"), broken), "A broken game remains the selected restored project");
                Check(((Control)Program.Field(main, "_workspaceSurface")).IsVisible, "Native project and agent controls are published without waiting for game readiness");
                Program.Pump(Task.Delay(4000));
                Program.Pump((Task)Call(preview, "StopPreviewAsync")!, 15);
                Check((bool)Property(preview, "CanCaptureGameScreenshot") == false,
                    "The unchanged test project remains open with its preview explicitly stopped");

                var core = ((CoreWebView2Controller)Program.Field(ai, "_controller")).CoreWebView2;
                core.AddWebResourceRequestedFilter("https://broken-repair.invalid/*", CoreWebView2WebResourceContext.All);

                const string page = """
                    <!doctype html><textarea id="editor" style="width:500px;height:180px"></textarea>
                    <button onclick="sent++">Send</button><main></main>
                    <script>
                    window.sent=0;window.uploads=[];
                    for(const name of ['dragenter','dragover','drop'])document.addEventListener(name,e=>{
                      e.preventDefault();if(name==='drop')for(const f of e.dataTransfer.files)uploads.push(f.name);
                    });
                    </script>
                    """;

                core.WebResourceRequested += (_, args) => args.Response = core.Environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes(page)), 200, "OK", "Content-Type: text/html; charset=utf-8");

                Call(ai, "Navigate", new Uri("https://broken-repair.invalid/chat"));
                Until(() => Read("!!document.querySelector('#editor')") == "true");
                var composer = Property(broken, "Workspace");
                var draft = (TextBox)Property(composer, "ActiveInput");
                draft.Text = "Repair this game's startup without removing its content.";
                ((ToggleButton)Program.Field(main, "_screenshot")).IsChecked = true;
                Program.Pump(Task.Delay(100));
                Call(main, "UpdatePostControls");
                Console.WriteLine("Posting state: starting=" + Program.Field(main, "_starting")
                    + "; restoring=" + Program.Field(main, "_restoringProjects")
                    + "; switching=" + Property(Program.Field(main, "_selection"), "IsSwitching")
                    + "; storage=" + Property(broken, "StorageBusy")
                    + "; export=" + Property(Property(broken, "Files"), "CanExport")
                    + "; mode=" + Property(composer, "SelectedMode"));
                var posting = (Control)Program.Field(Program.Field(main, "_postingBar"), "_project");
                Check(posting.IsEnabled, "Request changes remains enabled for a broken preview");
                var exported = (byte[])Call(Property(broken, "Files"), "CaptureExport", null!, "aider")!;
                Check(exported.Length > 0, "The native source export does not require a running game");
                Read("editor.focus();true");
                var postClock = Stopwatch.StartNew();
                Program.Pump((Task)Call(main, "HandoffProjectAsync", draft.Text)!, 25);
                var requests = (IDictionary)Property(broken, "Requests");
                Check(requests.Count == 1 && (bool)Program.Field(main, "_handoffBusy") == false,
                    "A repair request with the legacy capture preference finishes posting and retains its response listener");
                var request = requests.Values.Cast<object>().Single();
                var packet = Property(request, "Packet");
                var attachments = ((IEnumerable)Property(packet, "Files")).Cast<string>().ToArray();
                Check(Property(packet, "ScreenshotFile") == null && attachments.Length == 2,
                    "The unavailable game screenshot is omitted while instruction and project attachments remain");
                // The outgoing file carries this request's identity in addition to the captured source.
                var upload = (ProjectUpload)Property(packet, "Upload");
                Check(File.ReadAllBytes(attachments.Single(path => Path.GetFileName(path) == upload.ProjectName)).SequenceEqual(upload.IdentifyProject(exported)),
                    "The repair attachment contains the exact native source export");
                var inserted = JsonSerializer.Deserialize<string>(Read("editor.value"))!;
                var expected = (string)Property(packet, "LaunchMessage");
                Console.WriteLine("Prompt text lengths: actual=" + inserted.Length + "; expected=" + expected.Length);
                Check(inserted.Replace("\r\n", "\n", StringComparison.Ordinal) == expected.Replace("\r\n", "\n", StringComparison.Ordinal)
                    && Read("sent") == "0", "The agent receives the repair prompt without pressing Send");
                var notice = (Control)Program.Field(main, "_notice");
                Check(!notice.IsVisible || !((string)Property(Program.Field(notice, "_message"), "Text"))
                    .Contains("without a snap", StringComparison.Ordinal),
                    "A retired capture preference cannot trigger an omission warning");
                Console.WriteLine("Repair request post=" + postClock.ElapsedMilliseconds + " ms.");
                Program.Pump((Task)Call(main, "ActivateGameAsync", healthy)!, 3);
                Program.Set(preview, "_suspensionTail", suspension.Task);
                var activationClock = Stopwatch.StartNew();
                Program.Pump((Task)Call(main, "ActivateGameAsync", broken)!, 3);
                Check(ReferenceEquals(Program.Field(main, "_activeProject"), broken)
                    && ((Task)Property(preview, "ProjectActivation")).IsCompleted == false,
                    "Project selection completes while its preview activation is deliberately blocked");
                Console.WriteLine("Native tab activation=" + activationClock.ElapsedMilliseconds + " ms.");
                suspension.SetResult(true);
                Check(File.ReadAllBytes(copy).SequenceEqual(created)
                    && File.ReadAllBytes(source).SequenceEqual(original), "Posting leaves the new game copy and original test HTML unchanged");

                string Read(string script)
                {
                    var task = core.ExecuteScriptAsync(script);
                    Program.Pump(task, 10);

                    return task.Result;
                }
            }
            finally
            {
                suspension.TrySetResult(true);
                var imports = (IDictionary)Program.Field(main, "_imports");
                foreach (var session in imports.Values.Cast<object>().ToArray())
                    Call(session, "Cancel");

                main.Close();
                Program.Pump((Task)Call(main, "CloseProjectAsync")!, 45);
                FixtureFolders.Delete(root);
            }
        }

        internal static void RunApply()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "repair-apply-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));
            Program.Pump(workspace.CreateAsync("Fixture", File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"))));
            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            Call(settings, "SaveOpenGames", root, new[] { "Fixture" }, "Fixture");
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));

            var agent = Program.Create("AgentDefinitionDto", "fixture", "Offline", "favicon",
                "https://offline.invalid/", "Private fixture", true, "", Array.Empty<string>());

            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            Call(catalog, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            var main = (Window)Program.Create("MainWindowView");
            Program.Set(main, "_settings", settings);
            Program.Set(main, "_agentCatalog", catalog);
            main.Position = new PixelPoint(-3000, 30);
            main.ShowActivated = false;
            var suspension = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task? renderer = null;

            try
            {
                main.Show();
                Program.Pump((Task)Program.Field(main, "_startupTask"), 30);
                var project = Program.Field(main, "_activeProject");
                var browser = Property(project, "Browser");
                Until(() => (string)Program.Field(browser, "_gameStartupPhase") == "ready");
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                Program.Set(browser, "_suspensionTail", suspension.Task);
                renderer = core.ExecuteScriptAsync("const blockedUntil=Date.now()+12000;while(Date.now()<blockedUntil){};true");
                var id = "diff-" + Guid.NewGuid().ToString("N");
                const string patch = "*** Begin Patch\n*** Add File: host/repair-check.js\n+export const repaired = true;\n*** End Patch\n";
                var clock = Stopwatch.StartNew();
                Program.Pump((Task)Call(browser, "ValidateDiffAsync", id, patch, CancellationToken.None)!, 4);
                Program.Pump((Task)Call(browser, "ApplyDiffAsync", id, patch, "Fixture")!, 5);
                Check(renderer.IsCompleted == false && ((Task)Property(browser, "ProjectRefresh")).IsCompleted == false,
                    "Patch validation and durable application finish while the preview renderer and suspension are blocked");
                Console.WriteLine("Native repair validation/apply=" + clock.ElapsedMilliseconds + " ms.");
                var session = (ProjectSession)Property(Property(Property(project, "Files"), "Engine"), "Session");
                var history = session.ReadHistoryAsync();
                Program.Pump(history);
                Check(history.Result.Count == 1, "The repair produces exactly one native History record");
                var export = (byte[])Call(Property(project, "Files"), "CaptureExport", null!, "aider")!;
                Check(Encoding.UTF8.GetString(export).Contains("export const repaired = true;", StringComparison.Ordinal),
                    "The repaired source is available before the preview refresh completes");
                Program.Pump((Task)Call(browser, "ChangeHistoryAsync", HistoryDirectionEnum.Undo, new[] { history.Result[0].Name })!, 5);
                var undone = (byte[])Call(Property(project, "Files"), "CaptureExport", null!, "aider")!;
                Check(Encoding.UTF8.GetString(undone).Contains("export const repaired = true;", StringComparison.Ordinal) == false,
                    "Undo also completes without waiting for the unavailable preview");
                Program.Pump((Task)Call(browser, "ChangeHistoryAsync", HistoryDirectionEnum.Redo, new[] { history.Result[0].Name })!, 5);
                var redone = (byte[])Call(Property(project, "Files"), "CaptureExport", null!, "aider")!;
                Check(Encoding.UTF8.GetString(redone).Contains("export const repaired = true;", StringComparison.Ordinal),
                    "Redo restores the exact repaired source while the preview is still blocked");
                suspension.SetResult(true);
                Program.Pump(renderer, 20);
                Program.Pump((Task)Property(browser, "ProjectRefresh"), 20);
                Check((bool)Program.Field(main, "_handoffBusy") == false
                    && (bool)Property(Program.Field(main, "_applicationCover"), "IsBusy") == false,
                    "Native operation admission and the application cover are released after the committed operation");
            }
            finally
            {
                suspension.TrySetResult(true);
                main.Close();
                Program.Pump((Task)Call(main, "CloseProjectAsync")!, 30);
                FixtureFolders.Delete(root);
            }
        }

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object? Call(object owner, string name, params object[] arguments)
            => owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(owner, arguments);

        private static void Until(Func<bool> ready)
        {
            var timer = Stopwatch.StartNew();
            while (ready() == false && timer.Elapsed < TimeSpan.FromSeconds(20))
                Program.Pump(Task.Delay(50));

            Check(ready(), "The offline repair composer is ready");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(
                    message);

            Console.WriteLine("PASS " + message);
        }
    }
}
