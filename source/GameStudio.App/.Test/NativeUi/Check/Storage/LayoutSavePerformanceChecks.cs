using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    // All writers and browser profiles belong to a fresh fixture, never the supplied project.
    internal static class LayoutSavePerformanceChecks
    {
        private sealed class TimedBridge : IGameDocumentBridge
        {
            private readonly IGameDocumentBridge _bridge;

            internal TimedBridge(IGameDocumentBridge bridge)
            {
                _bridge = bridge
                    ?? throw new ArgumentNullException(nameof(bridge));
            }

            public string ProcessDocument(string kind, string input, CancellationToken cancellation)
            {
                var timer = Stopwatch.StartNew();
                var reply = _bridge.ProcessDocument(kind, input, cancellation);
                var elapsed = timer.Elapsed.TotalMilliseconds;
                if (kind == "write")
                {
                    var header = reply.Substring(0, Math.Min(220, reply.Length)).Split('\n');

                    var mode = header.Length > 3
                        ? header[3]
                        : "no output";

                    Console.WriteLine($"Writer {mode} ms={elapsed:F1} input={input.Length} output={reply.Length}");
                }

                return reply;
            }
        }

        private sealed class TimedPlanner : IDataSavePlanner
        {
            private readonly IDataSavePlanner _planner;

            internal TimedPlanner(IDataSavePlanner planner)
            {
                _planner = planner
                    ?? throw new ArgumentNullException(nameof(planner));
            }

            public async Task<string> PlanDataAsync(DataSaveRequestDto request, CancellationToken cancellation)
            {
                var timer = Stopwatch.StartNew();
                var reply = await _planner.PlanDataAsync(request, cancellation).ConfigureAwait(false);
                Console.WriteLine("Data planner round trip ms=" + timer.Elapsed.TotalMilliseconds);

                return reply;
            }
        }

        internal static void Run(string sourceProject, string reportDirectory, bool holdPublication = false)
        {
            ArgumentNullException.ThrowIfNull(sourceProject);
            ArgumentNullException.ThrowIfNull(reportDirectory);
            var source = Path.GetFullPath(sourceProject);
            var report = Path.GetFullPath(reportDirectory);
            var artifacts = Path.Combine(FixtureFolders.Checkout, "artifacts", "check");

            if (report.StartsWith(artifacts + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == false)
                throw new InvalidOperationException(
                    "Reports must stay under artifacts/check.");

            var root = Path.Combine(AppContext.BaseDirectory, "layout-save-" + Guid.NewGuid().ToString("N"));
            var project = Path.Combine(root, "Workspace", "games", "Fixture");

            if (root.StartsWith(artifacts + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == false
                || report.Equals(source, StringComparison.OrdinalIgnoreCase)
                || report.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || root.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "Fixture/report paths must be isolated from the supplied project.");

            NoLinks(report);
            NoLinks(root);

            if (Directory.Exists(report) && Directory.EnumerateFileSystemEntries(report).Any())
                throw new InvalidOperationException(
                    "Use a fresh empty report directory to preserve earlier measurements.");

            var before = Inventory(source);
            Directory.CreateDirectory(report);
            FixtureFolders.Prepare(root);
            Directory.CreateDirectory(project);

            foreach (var path in before.Keys)
            {
                var destination = Path.Combine(project, path);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                var bytes = ReadShared(Path.Combine(source, path));
                File.WriteAllBytes(destination, bytes);
                var frozenInput = Path.Combine(report, "input-project", path);
                Directory.CreateDirectory(Path.GetDirectoryName(frozenInput)!);
                File.WriteAllBytes(frozenInput, bytes);
            }

            Require(Equal(before, Inventory(source)) && Equal(before, Inventory(project))
                && Equal(before, Inventory(Path.Combine(report, "input-project"))),
                "The copied game/history/User snapshot is coherent and byte-identical.");
            File.WriteAllText(Path.Combine(report, "source-snapshot.json"), JsonSerializer.Serialize(before, Options));
            var copiedHtml = File.ReadAllText(Path.Combine(project, "game.html"));
            var container = ContainerCodec.Read(copiedHtml);
            var threeDimensional = container.Resources.Any(item => item.Path == "data/village-layout.json");

            if (threeDimensional == false && container.Resources.Any(item => item.Path == "data/scene-layout.json") == false)
                throw new InvalidOperationException(
                    "The layout-save harness supports village-layout or scene-layout documents.");

            var documentKey = threeDimensional
                ? "village-layout"
                : "scene-layout";

            var bridge = Assembly.Load("GameStudio.App").GetType("GameStudio.App.EngineBridgeService")!;
            bridge.GetMethod("Start")!.Invoke(null, null);

            var opening = (Task)Assembly.Load("GameStudio.App").GetType("GameStudio.App.NativeProjectEngine")!
                .GetMethod("OpenAsync")!.Invoke(null, new object[] { root, "Fixture", CancellationToken.None })!;

            Program.Pump(opening, 60);
            var engine = opening.GetType().GetProperty("Result")!.GetValue(opening)!;
            using var engineOwner = (IDisposable)engine;
            var session = (ProjectSession)engine.GetType().GetProperty("Session")!.GetValue(engine)!;
            var history = session.ReadHistoryAsync();
            Program.Pump(history, 60);
            var initialHistoryCount = history.Result.Count;
            var initialAppliedCount = history.Result.Count(item => item.State == HistoryStateEnum.Applied);
            Console.WriteLine("SETUP Opened copied history: " + initialHistoryCount + " records.");

            // Reuse the exact instrumented image when comparing two different publishers.
            var preloaded = history.Result.Any(item => item.Name == "diff-layout-save-harness.xml" && item.State == HistoryStateEnum.Applied);
            if (preloaded == false)
            {
                var patch = "*** Begin Patch\n"
                    + (threeDimensional
                        ? Before(container, "host/editor.js", "return Object.freeze({show,enter", EditorProbe)
                        : Before(container, "host/main.js", "await gameHost.ready();", TwoDimensionalProbe))
                    + "*** End Patch\n";

                var preparation = session.PreparePatchAsync("diff-layout-save-harness", patch);
                Program.Pump(preparation, 60);
                using (var prepared = preparation.Result)
                {
                    Program.Pump(prepared.CommitAsync(), 60);
                }

                Console.WriteLine("SETUP Committed private timing hooks through normal patch validation/history.");
                foreach (var relative in Inventory(project).Keys)
                {
                    var target = Path.Combine(report, "instrumented", relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllBytes(target, ReadShared(Path.Combine(project, relative)));
                }
            }

            var appliedBeforeSaves = preloaded
                ? initialAppliedCount
                : initialAppliedCount + 1;

            Program.Pump((Task)engine.GetType().GetMethod("CloseAsync")!.Invoke(engine, null)!, 60);

            FixtureFolders.Use(root);
            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            settings.GetType().GetMethod("SaveOpenGames")!.Invoke(settings, new object[] { root, new[] { "Fixture" }, "Fixture" });
            var store = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));

            var agent = Program.Create("AgentDefinitionDto", "fixture", "Offline fixture", "https://example.invalid/icon.png",
                "https://example.invalid/", "Isolated save measurement", false, "", Array.Empty<string>());

            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            var catalog = Program.Create("AgentCatalogDto", agents, Array.Empty<string>());
            store.GetType().GetMethod("Save")!.Invoke(store, new[] { catalog });
            var window = (Window)Program.Create("MainWindowView");
            Program.Set(window, "_settings", settings);
            Program.Set(window, "_agentCatalog", store);
            window.Position = new PixelPoint(-3000, 30);
            window.ShowActivated = false;

            window.Show();
            Program.Pump((Task)Program.Field(window, "_startupTask"), 60);
            var browser = (Control)Program.Field(window, "_studio");
            var active = ((IList)Program.Field(window, "_projects"))[0]!;
            var files = active.GetType().GetProperty("Files")!.GetValue(active)!;
            engine = files.GetType().GetProperty("Engine")!.GetValue(files)!;
            session = (ProjectSession)engine.GetType().GetProperty("Session")!.GetValue(engine)!;
            session.DataPlanner = new TimedPlanner(session.DataPlanner!);
            ContainerCodec.Bridge = new TimedBridge(ContainerCodec.Bridge!);
            var runs = new List<JsonElement>();
            string? lastBefore = null;
            string? lastAfter = null;
            PublicationGateStorage? publicationGate = null;

            try
            {
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 60);
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                CoreWebView2Frame? frame = null;
                core.FrameCreated += (_, args) => frame = args.Frame;
                Wait(() =>
                {
                    var ready = core.ExecuteScriptAsync("!!window.gameStudioShell?.currentProject()&&document.getElementById('gameModeStatus')?.textContent==='Authoring tools enabled'");
                    Program.Pump(ready, 30);

                    return ready.Result == "true";
                });
                core.Reload();
                Wait(() => frame != null && FrameRead("document.documentElement.dataset.layoutSaveHarness") == "ready");
                var observer = core.ExecuteScriptAsync(ObserveRequest);
                Program.Pump(observer, 30);
                Require(observer.Result == "true", "The Host timing observer is ready.");
                Wait(() =>
                {
                    var mode = core.ExecuteScriptAsync("document.getElementById('editorModeBtn')?.getAttribute('aria-checked')==='true'");
                    Program.Pump(mode, 30);

                    return mode.Result == "true";
                });
                Program.Pump((Task)engine.GetType().GetProperty("FollowUpCompletion")!.GetValue(engine)!, 60);
                Console.WriteLine("SETUP Full Studio window, real game and wrapper confirmed Editor mode.");

                if (holdPublication)
                {
                    publicationGate = new PublicationGateStorage((IProjectStorage)Program.Field(session, "_storage"));
                    Program.Set(session, "_storage", publicationGate);
                }

                for (var run = 0; run < 3; run++)
                {
                    lastBefore = Hash(File.ReadAllBytes(Path.Combine(project, "game.html")));

                    var listener = run == 0
                        ? ObserveReply
                        : "";

                    var body = listener + "(async()=>{try{const value=await window.__layoutSaveHarness();document.documentElement.dataset.layoutSaveResult=JSON.stringify({run:"
                        + run + ",ok:true,value});}catch(e){document.documentElement.dataset.layoutSaveResult=JSON.stringify({run:"
                        + run + ",ok:false,error:String(e),trace:window.__layoutSaveTrace});}})();";

                    var inject = "(()=>{delete document.documentElement.dataset.layoutSaveResult;const s=document.createElement('script');s.textContent="
                        + JsonSerializer.Serialize(body) + ";document.head.append(s);s.remove();})();";

                    FrameRead(inject);
                    string? recoveryProject = null;

                    if (publicationGate != null && run == 0)
                    {
                        Program.Pump(publicationGate.Entered.Task, 30);
                        var applicationGate = (SemaphoreSlim)active.GetType().GetProperty("ApplicationGate")!.GetValue(active)!;
                        Require((bool)active.GetType().GetProperty("StorageBusy")!.GetValue(active)! && applicationGate.CurrentCount == 0,
                            "Native storage remains busy until publication finishes.");
                        Require(FrameRead("document.documentElement.dataset.layoutSaveResult") == null,
                            "The editor receives no success while HTML replacement is blocked.");
                        Require(Hash(File.ReadAllBytes(Path.Combine(project, "game.html"))) == lastBefore
                            && File.Exists(Path.Combine(project, "state/transition.xml")),
                            "Recovery XML is durable before HTML replacement.");
                        var capture = session.CaptureSourceAsync();
                        Program.Pump(Task.Delay(75));
                        Require(!capture.IsCompleted, "Native source capture waits for the save.");
                        recoveryProject = CaptureAcceptedCopy(project, report);
                        publicationGate.Release.TrySetResult(true);
                        Program.Pump(capture, 60);
                    }

                    Wait(() =>
                    {
                        var text = FrameRead("document.documentElement.dataset.layoutSaveResult");
                        if (text == null)
                            return false;

                        using var response = JsonDocument.Parse(text);

                        return response.RootElement.GetProperty("run").GetInt32() == run;
                    });
                    using var result = JsonDocument.Parse(FrameRead("document.documentElement.dataset.layoutSaveResult")!);
                    Require(result.RootElement.GetProperty("ok").GetBoolean(), "The real editor Save button completed without failure: " + result.RootElement);
                    var value = result.RootElement.GetProperty("value").Clone();
                    runs.Add(value);
                    File.WriteAllText(Path.Combine(report, "sample-" + run + ".json"), JsonSerializer.Serialize(value, Options));
                    Console.WriteLine("SAVE " + run + ": " + value);

                    if (recoveryProject != null)
                    {
                        var recoveredHash = RecoverAcceptedCopy(recoveryProject, lastBefore!, appliedBeforeSaves + 1);
                        Require(Hash(File.ReadAllBytes(Path.Combine(project, "game.html"))) == recoveredHash,
                            "Completed save and restart recovery produce byte-identical HTML.");
                    }

                    lastAfter = Hash(File.ReadAllBytes(Path.Combine(project, "game.html")));
                    var saved = session.ReadAuthoredAsync();
                    Program.Pump(saved, 60);
                    using var payload = JsonDocument.Parse(saved.Result.Single(item => item.Key == documentKey).PayloadJson);

                    var position = threeDimensional
                        ? payload.RootElement.GetProperty("items").EnumerateArray()
                            .Single(item => item.GetProperty("id").GetString() == value.GetProperty("id").GetString()).GetProperty("x").GetDouble()
                        : payload.RootElement.GetProperty("layout").GetProperty("trees")[0].GetProperty("x").GetDouble();

                    Require(position == value.GetProperty("x").GetDouble(), "The moved prop is embedded in the private game HTML.");
                }

                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                var rows = session.ReadHistoryAsync();
                Program.Pump(rows, 60);
                Require(rows.Result.Count == appliedBeforeSaves + 3, "Each Save adds exactly one Data history entry, alongside one instrumentation patch.");
                Program.Pump(session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows.Result[0].Name }), 60);
                Require(Hash(File.ReadAllBytes(Path.Combine(project, "game.html"))) == lastBefore, "Undo restores the exact pre-save private game.");
                Program.Pump(session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { rows.Result[0].Name }), 60);
                Require(Hash(File.ReadAllBytes(Path.Combine(project, "game.html"))) == lastAfter, "Redo restores the exact saved private game.");
                if (preloaded)
                {
                    var saves = rows.Result.Take(3).Select(row => row.Name).ToArray();
                    Program.Pump(session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, saves), 60);
                    Require(Hash(ReadShared(Path.Combine(project, "game.html"))) == before["game.html"],
                        "Undo across all three Data saves restores the exact input packing.");
                    Program.Pump(session.ChangeHistoryAsync(HistoryDirectionEnum.Redo, saves.Reverse().ToArray()), 60);
                    Require(Hash(ReadShared(Path.Combine(project, "game.html"))) == lastAfter,
                        "Redo across the packing transition restores the exact final game.");
                }

                Require(Directory.Exists(Path.Combine(project, "source")) == false,
                    "Apply, Data saves and History moves create no source folder.");
                var snapshot = (Task<SourceExportDto>)engine.GetType().GetMethod("PrepareSourceAsync")!.Invoke(engine, new object[] { CancellationToken.None })!;
                Program.Pump(snapshot, 60);
                Require(snapshot.Result.SourceHash == lastAfter
                    && snapshot.Result.Documents.Any(document => document.Path == "data/" + documentKey + ".json")
                    && Directory.Exists(Path.Combine(project, "source")) == false,
                    "The next upload snapshot includes saved Data from the exact Redo game without writing a source folder.");
                Require(Equal(before, Inventory(source)), "The supplied live game, history and User files remain byte-identical.");

                var historyBytes = rows.Result.Take(3).Reverse()
                    .Select(row => new FileInfo(Path.Combine(project, "state", "applied", row.Name)).Length).ToArray();

                var resultReport = new
                {
                    sourceProject = source, fixtureRoot = root, documentKey, gameBytes = Encoding.UTF8.GetByteCount(copiedHtml),
                    initialHistoryCount, initialAppliedCount, preloaded, historyBytes, debuggerAttached = Debugger.IsAttached, runs,
                    sourceUnchanged = true, exactUndoRedo = true, heldPublication = holdPublication, composition = "Full MainWindowView with native History and normal save wiring",
                    measurement = "Actual Save-button click to confirmed status DOM; Host request arrival and game reply arrival timestamps; offscreen WebView, no physical repaint claim."
                };

                File.WriteAllText(Path.Combine(report, "results.json"), JsonSerializer.Serialize(resultReport, Options));

                string? FrameRead(string expression)
                {
                    var read = frame!.ExecuteScriptAsync(expression);
                    Program.Pump(read, 60);
                    using var json = JsonDocument.Parse(read.Result);

                    return json.RootElement.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                        ? null
                        : json.RootElement.ToString();
                }
            }
            finally
            {
                publicationGate?.Release.TrySetResult(true);
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                window.Close();
                Wait(() => (bool)Program.Field(window, "_closeReady"));
                Program.Pump((Task)engine.GetType().GetMethod("CloseAsync")!.Invoke(engine, null)!, 60);
                bridge.GetMethod("Stop")!.Invoke(null, null);
            }
        }

        private static string CaptureAcceptedCopy(string project, string report)
        {
            var destination = Path.Combine(report, "accepted-recovery-project");

            if (Directory.Exists(destination))
                throw new InvalidOperationException(
                    "Use a fresh destination for the accepted-save recovery copy.");

            var paths = new List<string> { "game.html", "state/base.html", "state/stage.xml", "state/transition.xml" };
            foreach (var folder in new[] { "state/applied", "state/redo", "user" })
            {
                var directory = Path.Combine(project, folder);

                if (Directory.Exists(directory))
                    paths.AddRange(Directory.GetFiles(directory).Where(file => file.EndsWith(".xml", StringComparison.Ordinal)
                        || file.EndsWith(".json", StringComparison.Ordinal)).Select(file => Path.GetRelativePath(project, file)));
            }

            foreach (var path in paths)
            {
                var source = Path.Combine(project, path);
                var target = Path.Combine(destination, path);
                NoLinks(source);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, ReadShared(source));
            }

            return destination;
        }

        private static string RecoverAcceptedCopy(string destination, string beforeHash, int expectedHistory)
        {
            var opened = ProjectSession.OpenAsync(new FileProjectStorage(destination));
            Program.Pump(opened, 60);
            using var recovered = opened.Result;

            try
            {
                var history = recovered.ReadHistoryAsync();
                Program.Pump(history, 60);
                Require(history.Result.Count == expectedHistory, "Reopening the staged real-game snapshot completes exactly one Data record.");
                var afterHash = Hash(File.ReadAllBytes(Path.Combine(destination, "game.html")));
                Program.Pump(recovered.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { history.Result[0].Name }), 60);
                Require(Hash(File.ReadAllBytes(Path.Combine(destination, "game.html"))) == beforeHash,
                    "Recovered real-game receipt has exact binary Undo.");
                Program.Pump(recovered.ChangeHistoryAsync(HistoryDirectionEnum.Redo, new[] { history.Result[0].Name }), 60);
                Require(Hash(File.ReadAllBytes(Path.Combine(destination, "game.html"))) == afterHash,
                    "Recovered real-game receipt has exact binary Redo.");
                Require(File.Exists(Path.Combine(destination, "state/stage.xml")) == false
                    && File.Exists(Path.Combine(destination, "state/transition.xml")) == false,
                    "Real-game restart recovery removes the existing temporary XML files.");

                return afterHash;
            }
            finally
            {
                Program.Pump(recovered.CloseAsync(), 60);
            }
        }

        private static string Before(GameContainerDto game, string path, string marker, string inserted, bool header = true)
        {
            var line = game.Resources.Single(item => item.Path == path).Lines.Single(item => item.Contains(marker, StringComparison.Ordinal));

            var fileHeader = header
                ? "*** Update File: " + path + "\n"
                : "";

            return fileHeader + "@@\n"
                + string.Join("\n", inserted.Split('\n').Select(item => "+" + item)) + "\n " + line + "\n";
        }

        // Observe the frame boundary without patching the protected storage module.
        private const string ObserveRequest = """
window.addEventListener('message',event=>{
 const received=performance.timeOrigin+performance.now();
 if(typeof event.data!=='string'||!event.source)return;
 let m;try{m=JSON.parse(event.data);}catch{return;}
 if(m?.channel==='gamestudio.storage/v1'&&m.action==='save'&&m.kind==='data')
  event.source.postMessage({layoutProbe:true,received,requestId:m.requestId,requestCharacters:event.data.length},'*');
},true);
true;
""";

        private const string ObserveReply = """
window.addEventListener('message',event=>{
 const trace=window.__layoutSaveTrace;
 if(!trace||event.source!==window.parent)return;
 if(event.data?.layoutProbe){
  const {received,requestId,requestCharacters}=event.data;
  Object.assign(trace,{requestMs:received-performance.timeOrigin,requestId,requestCharacters});
  return;
 }
 if(typeof event.data!=='string'||!trace.requestId)return;
 let m;try{m=JSON.parse(event.data);}catch{return;}
 if(m?.channel==='gamestudio.storage/v1'&&m.requestId===trace.requestId)trace.replyMs=performance.now();
},true);
""";

        private const string EditorProbe = """
 window.__layoutSaveHarness=async()=>{
  enter();if(!editing)throw new Error('Editor did not enter');
  const moved=performance.now(),item=draft[0],x=item.x+0.25;
  setDraft(placeInstance(draft,item.id,x,item.y,item.z));queueSync();
  const deadline=performance.now()+45000;
  while(!layoutDoc.state.dirty){if(performance.now()>deadline)throw new Error('Draft did not stage');await new Promise(r=>setTimeout(r,10));}
  const staged=performance.now();window.__layoutSaveTrace={};
  let last=performance.now(),maxTimerGapMs=0;
  const timer=setInterval(()=>{const now=performance.now();maxTimerGapMs=Math.max(maxTimerGapMs,now-last);last=now;},25);
  try{
   const clicked=performance.now();root.querySelector('[data-action=save]').click();
   while(saving){if(performance.now()>deadline)throw new Error('Save did not settle');await new Promise(r=>setTimeout(r,10));}
   const confirmed=performance.now(),trace=window.__layoutSaveTrace;
   if(statusError||hasUnsavedEdits()||!trace.requestMs||!trace.replyMs)throw new Error('Save failed or performed no write: '+status.textContent);
   return{id:item.id,x,moveToStagedMs:staged-moved,clickToConfirmedMs:confirmed-clicked,
    clickToRequestMs:trace.requestMs-clicked,requestToReplyMs:trace.replyMs-trace.requestMs,
    replyToConfirmedMs:confirmed-trace.replyMs,requestCharacters:trace.requestCharacters,maxTimerGapMs,status:status.textContent};
  }finally{clearInterval(timer);}
 };
 document.documentElement.dataset.layoutSaveHarness='ready';
""";

        private const string TwoDimensionalProbe = """
window.__layoutSaveHarness=async()=>{
 const moved=performance.now();if(!game.editMode)saveEditBtn.click();
 const item=game.trees[0],x=item.x+15;
 await runEditCommand(()=>game.setEntityPosition({kind:'tree',group:'trees',index:0,item},x,item.y));
 if(!layoutDocument.state.dirty)throw new Error('Tree movement did not stage a changed layout');
 const staged=performance.now();window.__layoutSaveTrace={};
 let last=performance.now(),maxTimerGapMs=0;
 const timer=setInterval(()=>{const now=performance.now();maxTimerGapMs=Math.max(maxTimerGapMs,now-last);last=now;},25);
 try{
  const clicked=performance.now(),deadline=clicked+45000;saveEditBtn.click();
  while(editBusy||layoutSaving||queuedEdits){if(performance.now()>deadline)throw new Error('Save did not settle');await new Promise(r=>setTimeout(r,10));}
  const confirmed=performance.now(),trace=window.__layoutSaveTrace;
  if(layoutBlocked||layoutPending()||game.editMode||!trace.requestMs||!trace.replyMs||layoutNotice!=='Layout saved')throw new Error('Save failed or performed no write: '+layoutNotice);
  return{id:'tree-0',x,moveToStagedMs:staged-moved,clickToConfirmedMs:confirmed-clicked,
   clickToRequestMs:trace.requestMs-clicked,requestToReplyMs:trace.replyMs-trace.requestMs,
   replyToConfirmedMs:confirmed-trace.replyMs,requestCharacters:trace.requestCharacters,maxTimerGapMs,status:layoutNotice};
 }finally{clearInterval(timer);}
};
document.documentElement.dataset.layoutSaveHarness='ready';
""";

        private static void Wait(Func<bool> predicate)
        {
            var deadline = Stopwatch.StartNew();
            while (predicate() == false)
            {
                if (deadline.Elapsed > TimeSpan.FromSeconds(60))
                    throw new TimeoutException(
                        "The isolated layout save did not complete.");

                Program.Pump(Task.Delay(40));
            }
        }

        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

        private static SortedDictionary<string, string> Inventory(string root)
        {
            foreach (var pending in new[] { "state/transition.xml", "state/stage.xml", ".checkpoint-operation" })
                if (File.Exists(Path.Combine(root, pending)) || Directory.Exists(Path.Combine(root, pending)))
                    throw new IOException(
                        "An in-flight transition prevents a coherent benchmark snapshot.");

            var files = new List<string> { "game.html", "state/base.html" };
            foreach (var folder in new[] { "state/applied", "state/redo", "user" })
            {
                var directory = Path.Combine(root, folder);
                if (Directory.Exists(directory))
                    files.AddRange(Directory.GetFiles(directory).Where(file => file.EndsWith(".xml", StringComparison.Ordinal)
                        || file.EndsWith(".json", StringComparison.Ordinal)).Select(file => Path.GetRelativePath(root, file)));
            }

            var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var relative in files)
            {
                var path = Path.Combine(root, relative);
                NoLinks(path);
                result.Add(relative.Replace('\\', '/'), Hash(ReadShared(path)));
            }

            return result;
        }

        private static void NoLinks(string path)
        {
            for (var item = path; item != null; item = Path.GetDirectoryName(item))
                if ((File.Exists(item) || Directory.Exists(item)) && (File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException(
                        "Snapshot/report links are not admitted.");
        }

        private static byte[] ReadShared(string path)
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var output = new MemoryStream();
            input.CopyTo(output);

            return output.ToArray();
        }

        private static string Hash(byte[] bytes)
            => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        private static bool Equal(SortedDictionary<string, string> left, SortedDictionary<string, string> right)
            => left.Count == right.Count && left.All(row => right.TryGetValue(row.Key, out var hash) && hash == row.Value);

        private static void Require(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
