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
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class PostingListeningChecks
    {
        public static void Run(bool capture = false)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "posting-listening-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var template = File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"));
            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));
            Program.Pump(workspace.CreateAsync("Fixture", template));

            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            Call(settings, "SaveOpenGames", root, new[] { "Fixture" }, "Fixture");

            var catalog = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));

            var agent = Program.Create("AgentDefinitionDto", "fixture", "Posting fixture", "favicon",
                "https://posting-listening.invalid/chat", "Offline fixture", false, "", Array.Empty<string>(), "", "", null!,
                Enum.Parse(settings.GetType().Assembly.GetType("GameStudio.App.AgentDiffFormatEnum")!, "V4A"));

            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            Call(catalog, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));

            var main = (Window)Program.Create("MainWindowView");
            Program.Set(main, "_settings", settings);
            Program.Set(main, "_agentCatalog", catalog);
            main.Position = new PixelPoint(-3000, 30);
            main.ShowActivated = false;

            try
            {
                main.Show();
                Program.Pump((Task)Program.Field(main, "_startupTask"), 60);
                var owner = Program.Field(main, "_activeProject");
                var browser = Program.Field(main, "_ai");
                Program.Pump((Task)Property(browser, "WhenInitialized"), 30);
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                core.AddWebResourceRequestedFilter("https://posting-listening.invalid/*", CoreWebView2WebResourceContext.All);

                core.WebResourceRequested += (_, args) => args.Response = core.Environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes("<!doctype html><textarea id='editor' style='width:500px;height:180px'></textarea><main></main><script>window.blocked=0;window.blockNext=true;editor.addEventListener('input',()=>{if(!blockNext)return;blockNext=false;blocked++;const end=Date.now()+2000;while(Date.now()<end){}});for(const name of ['dragenter','dragover','drop'])document.addEventListener(name,e=>e.preventDefault());</script>")),
                    200, "OK", "Content-Type: text/html; charset=utf-8");

                Call(browser, "Navigate", new Uri("https://posting-listening.invalid/chat"));
                Until(() => Read("!!document.querySelector('#editor')") == "true");
                Program.Set(browser, "_postingTransport", Program.Create("BrowserPostingTransport", TimeSpan.FromMilliseconds(500)));
                ((ToggleButton)Program.Field(main, "_screenshot")).IsChecked = false;
                var prompt = Property(owner, "Workspace");
                var draft = (TextBox)Property(prompt, "ActiveInput");
                draft.Text = "Keep my project instruction";

                Read("window.refusedDrops=0;document.addEventListener('drop',()=>refusedDrops++);document.body.insertAdjacentHTML('beforeend','<img id=cover style=\"position:fixed;inset:0;width:100%;height:100%\">');true");
                Program.Pump((Task)Call(main, "HandoffProjectAsync", draft.Text)!, 30);
                Check(((IDictionary)Property(owner, "Requests")).Count == 0
                    && ((IEnumerable)Call(Property(owner, "Activities"), "Snapshot")!).Cast<object>().Any() == false
                    && Read("window.refusedDrops") == "0" && draft.Text == "Keep my project instruction"
                    && (bool)Program.Field(main, "_handoffBusy") == false,
                    "Image-covered input refuses normally without uploads, activities or lost draft/admission");
                Read("document.querySelector('#cover').remove();editor.style.display='none';true");
                Program.Pump((Task)Call(main, "HandoffProjectAsync", draft.Text)!, 30);
                Check(((IDictionary)Property(owner, "Requests")).Count == 0 && Read("window.refusedDrops") == "0"
                    && draft.Text == "Keep my project instruction" && (bool)Program.Field(main, "_handoffBusy") == false,
                    "Unavailable input also preserves the draft without posting or starting a listener");
                Read("editor.style.display='';true");

                Program.Pump((Task)Call(main, "HandoffProjectAsync", draft.Text)!, 30);
                var requests = (IDictionary)Property(owner, "Requests");
                Check(requests.Count == 1 && draft.Text == "Keep my project instruction",
                    "An uncertain project insertion preserves the draft and its registered activity");
                var request = requests.Values.Cast<object>().Single();
                var packet = Property(request, "Packet");
                var instructions = File.ReadAllText((string)Property(packet, "InstructionFile"));
                Check((string)Property(packet, "OutgoingFormat") == "v4a" && instructions.Contains("*** Begin Patch", StringComparison.Ordinal)
                    && instructions.Contains("<<<<<<< SEARCH", StringComparison.Ordinal) == false,
                    "The actual native upload uses the selected agent's V4A override instead of today's Aider default");
                var activityId = (string)Property(packet, "ActivityId");
                var listenerId = (string)Property(packet, "DiffId");
                var imports = (IDictionary)Program.Field(main, "_imports");
                Check((bool)Property(imports[activityId]!, "IsBusy"), "Posting timeout does not stop project listening");
                Program.Pump(Task.Delay(2200));
                Check(Read("window.blocked") == "1", "The controlled native input delay finishes without holding the page indefinitely");

                if (capture)
                    core.PermissionRequested += (_, args) =>
                    {
                        if (args.PermissionKind == CoreWebView2PermissionKind.MultipleAutomaticDownloads)
                        {
                            args.State = CoreWebView2PermissionState.Allow;
                            args.SavesInProfile = false;
                        }
                    };
                ShowPatch("*** Begin Patch\n*** Update File: host/missing.js\n@@\n-missing\n+new\n*** End Patch\n");
                var activities = Property(owner, "Activities");
                Until(() => Rows().Any(row => (string)Property(row, "Phase") == "rejected"));
                var row = Rows().Single();
                var failure = ((IEnumerable)Property(row, "Failures")).Cast<object>().Single();
                Read("window.blockNext=true");
                var faultPost = (Task)Call(main, "PostActivityErrorAsync", owner, row, failure)!;

                try
                {
                    Program.Pump(faultPost, 10);
                }
                catch (Exception) when (faultPost.IsFaulted)
                {
                }

                Check(faultPost.IsFaulted && (bool)Property(imports[activityId]!, "IsBusy"),
                    "A fault-post acknowledgement timeout preserves the rejected-but-listening activity");
                var pane = (Control)Property(owner, "ActivityPane");
                var faultView = pane.GetVisualDescendants().OfType<Control>().Single(view => AutomationProperties.GetAutomationId(view) == "ActivityFailure-" + Property(failure, "Id"));
                Check((bool)Property(faultView, "IsExpanded"), "A timed-out correction post keeps the fault expanded for retry");
                Program.Pump(Task.Delay(2200));
                ShowPatch("*** Begin Patch\n*** Add File: host/posting-check.js\n+export const delivered = true;\n*** End Patch\n");
                Until(() => Rows().Any(item => (string)Property(item, "Phase") == "ready"));

                if (capture)
                    Check(!(bool)Program.Field(main, "_resourcePreviewOpen"), "Invalid then corrected downloads use the same request without a Resource overlay");

                var apply = Program.Create("ActivityActionRequestDto", Property(owner, "Id"), activityId,
                    Enum.Parse(main.GetType().Assembly.GetType("GameStudio.App.ActivityActionEnum")!, "ApplyUpdate"), null!);

                Program.Pump((Task)Call(main, "HandleActivityActionAsync", apply)!);
                Program.Pump((Task)Property(request, "Completion"), 20);
                Check(requests.Count == 0 && Rows().Any() == false,
                    "A subsequent corrected patch completes the same activity after posting timeouts");
                var engineSession = (GameStudio.Engine.ProjectSession)Property(Property(Property(owner, "Files"), "Engine"), "Session");
                var history = engineSession.ReadHistoryAsync();
                Program.Pump(history);
                Check(history.Result.Single().Agent is { Id: "fixture", Name: "Posting fixture" },
                    "The actual agent activity carries its catalog identity into committed history");

                Call(prompt, "SelectMode", Enum.Parse(prompt.GetType().GetProperty("SelectedMode")!.PropertyType, "Resource"));
                draft.Text = "Keep my resource instruction";
                Read("window.blockNext=true");
                Program.Pump((Task)Call(main, "PostResourceAsync")!, 30);
                var resources = (IDictionary)Program.Field(main, "_resources");
                if (Property(prompt, "SelectedMode").ToString() != "Resource")
                {
                    Check(resources.Count == 0 && draft.Text == "Keep my resource instruction",
                        "The retired Resource mode cannot start a listener or consume a draft");

                    return;
                }
                Check(resources.Count == 1 && (bool)Property(resources.Values.Cast<object>().Single(), "IsListening")
                    && draft.Text == "Keep my resource instruction",
                    "Resource insertion timeout retains its listener and original instruction");
                Program.Pump(Task.Delay(2200));
                var resource = resources.Values.Cast<object>().Single();
                Program.Set(main, "_ai", null!);
                var resourceId = (string)Property(resource, "Id");

                var delivery = "GAMESTUDIO_RESOURCE_BEGIN:" + resourceId
                    + "\nNAME: Received after timeout\nDESCRIPTION: Offline fixture\nPAYLOAD: INLINE\nFILENAME: index.html\nCONTENT:\n<!doctype html><title>Received</title>\n"
                    + "GAMESTUDIO_RESOURCE_END:" + resourceId;

                Read("(()=>{const pre=document.createElement('pre');pre.textContent=" + JsonSerializer.Serialize(delivery)
                    + ";document.querySelector('main').replaceChildren(pre)})()");
                Until(() => resource.GetType().GetProperty("Bundle")!.GetValue(resource) != null);
                Check((bool)Property(resource, "IsListening") == false,
                    "A later resource delivery completes acquisition after the posting timeout");
                Program.Pump(((ValueTask)Call(resource, "DisposeAsync")!).AsTask());
                resources.Clear();

                string Read(string script)
                {
                    var task = core.ExecuteScriptAsync(script);
                    Program.Pump(task);

                    return task.Result;
                }

                void ShowPatch(string patch)
                {
                    if (capture)
                    {
                        var text = "GAMESTUDIO_DIFF_BEGIN:" + listenerId + "\n" + patch + "GAMESTUDIO_DIFF_END:" + listenerId;

                        var script = "(()=>{const a=document.createElement('a');a.download='answer.patch';a.href=URL.createObjectURL(new Blob(["
                            + JsonSerializer.Serialize(text) + "]));a.click()})()";

                        Program.Pump(core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression = script, userGesture = true })));

                        return;
                    }

                    Read("(()=>{document.querySelector('main').replaceChildren();const pre=document.createElement('pre');pre.textContent="
                        + JsonSerializer.Serialize("GAMESTUDIO_DIFF_BEGIN:" + listenerId + "\n" + patch + "GAMESTUDIO_DIFF_END:" + listenerId)
                        + ";document.querySelector('main').append(pre)})()");
                }

                System.Collections.Generic.IEnumerable<object> Rows()
                    => ((IEnumerable)Call(activities, "Snapshot")!).Cast<object>();
            }
            finally
            {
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

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object? Call(object owner, string name, params object[] arguments)
            => owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(owner, arguments);

        private static void Until(Func<bool> ready)
        {
            var timer = Stopwatch.StartNew();
            while (ready() == false && timer.Elapsed < TimeSpan.FromSeconds(20))
                Program.Pump(Task.Delay(50));
            Check(ready(), "Offline listening fixture reached its expected state");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
