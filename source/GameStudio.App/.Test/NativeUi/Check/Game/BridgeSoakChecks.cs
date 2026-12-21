using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal sealed class BridgeSoakChecks
    {
        private static readonly Type Service = Assembly.Load("GameStudio.App").GetType("GameStudio.App.EngineBridgeService")!;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly List<string> _catalogs = new();
        private readonly HashSet<int> _owned = new();

        private static IGameDocumentBridge Current
            => (IGameDocumentBridge)Service.GetProperty("Current")!.GetValue(null)!;

        private static int Count(string name)
            => (int)Service.GetProperty(name)!.GetValue(Current)!;

        private static CoreWebView2 Core
            => (CoreWebView2)Program.Field(Program.Field(Current, "_transport"), "_core");

        private static void Wait(Func<bool> check, int seconds = 65)
        {
            var elapsed = Stopwatch.StartNew();
            while (!check())
            {
                if (elapsed.Elapsed.TotalSeconds >= seconds)
                    throw new TimeoutException(
                        "Bridge did not reach the expected state.");

                Program.Pump(Task.Delay(20));
            }
        }

        // Exercise full production publication without adding History entries.
        private static void Rebuild(string catalog)
        {
            var job = Task.Run(() =>
            {
                var request = "{}\n" + catalog;
                var result = Current.ProcessDocument("write", request, CancellationToken.None).Split('\n', 6);
                if (result.Length != 6 || result[3] != "full" || result[4] != catalog
                    || ContainerCodec.Read(result[5]).CatalogJson != catalog)
                    throw new InvalidOperationException(
                        "Unexpected publication result.");
            });

            Program.Pump(job, 60);
            job.GetAwaiter().GetResult();
        }

        private static void Start(PrivateRecordStore records)
        {
            Service.GetMethod("Start")!.Invoke(null, null);
            records.UserPlanner = (IUserSavePlanner)Current;
            Program.Pump(records.ReadInitialAsync(), 60);
        }

        private static void Stop()
            => Service.GetMethod("Stop")!.Invoke(null, null);

        public void Run(string mode)
        {
            var crash = mode == "--bridge-loss";
            var retention = mode == "--bridge-retention";
            var measure = mode == "--bridge-alloc";
            if (measure)
                FixtureFolders.RequireSampleWorkspace();

            // The failure probe must obstruct the actual profile, before long-path fallback applies.
            var root = Path.Combine(AppContext.BaseDirectory, Path.GetRandomFileName());
            FixtureFolders.Use(root);
            var app = Service.Assembly;
            var log = Program.Create("AppLog", Path.Combine(root, "Workspace"));
            app.GetType("GameStudio.App.Program")!.GetProperty("ErrorLog")!.SetValue(null, log);
            Console.WriteLine("Private fixture " + root);
            if (mode is "--bridge-lifetime" or "--bridge-close")
            {
                if (mode == "--bridge-close")
                    CheckWindowClose(root);
                else
                    CheckLifetime(root);

                FixtureFolders.Delete(root);

                return;
            }

            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));
            foreach (var name in new[] { "Metroidvania", "Willowmere", "Castle Town", "Sector Zero", "Voxel Racer" })
            {
                var source = FixtureFolders.GameFile(name);
                var folder = Directory.CreateDirectory(Path.Combine(root, "Workspace", "games", name));
                File.Copy(source, Path.Combine(folder.FullName, "game.html"));
                var opening = workspace.OpenAsync(name);
                Program.Pump(opening, 60);
                var project = opening.Result;

                try
                {
                    if (measure)
                    {
                        Measure(project.Session, new PrivateRecordStore(project.Storage), name);
                        continue;
                    }

                    project.Session.DataPlanner = TestUserPlanner.Instance;
                    Program.Pump(project.Session.WriteAuthoredAsync("soak", "{\"door\":42}", null), 60);
                    _catalogs.Add(ContainerCodec.Read(File.ReadAllText(Path.Combine(folder.FullName, "game.html"))).CatalogJson);
                }
                finally
                {
                    Program.Pump(project.CloseAsync(), 60);
                }

                if (crash || mode == "--bridge-limit")
                    break;
            }

            if (measure)
            {
                Stop();
                Console.WriteLine("PASS allocation workload");

                return;
            }

            var reopen = workspace.OpenAsync("Metroidvania");
            Program.Pump(reopen, 60);
            var active = reopen.Result;

            try
            {
                var records = new PrivateRecordStore(active.Storage);
                Start(records);
                Sample("start");
                if (mode == "--bridge-limit")
                    RetryLimit(records, active.Session);
                else if (crash)
                {
                    Crash(records, Path.Combine(root, "Workspace", "games", "Metroidvania"));
                    ShutdownDuringRecovery();
                }
                else
                    Soak(records, retention);
            }
            finally
            {
                Stop();
                Program.Pump(active.CloseAsync(), 60);
            }

            Program.Pump(Task.Delay(5000));
            Console.WriteLine("Remaining WebView processes after 5s: " + _owned.Count(Alive));
            if (_owned.Any(Alive))
            {
                var elapsed = Stopwatch.StartNew();
                while (_owned.Any(Alive) && elapsed.Elapsed.TotalSeconds < 25)
                    Program.Pump(Task.Delay(250));

                Console.WriteLine("Extra shutdown wait ms=" + elapsed.ElapsedMilliseconds);
                if (_owned.Any(Alive))
                    throw new InvalidOperationException(
                        "WebView processes still present after 30s: " + string.Join(",", _owned.Where(Alive)));
            }

            Console.WriteLine("PASS bridge investigation");
        }

        /// <summary>Hold a real game save between planning and commit while the main window closes.</summary>
        private static void CheckWindowClose(string root)
        {
            var workspace = Path.Combine(root, "Workspace");
            var template = File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"));
            Program.Pump(new ProjectWorkspace(workspace).CreateAsync("Alpha", template), 60);
            var settings = Program.Create("AppSettings", workspace);
            var store = Program.Create("AgentCatalogStore", workspace);
            var agents = Array.CreateInstance(Service.Assembly.GetType("GameStudio.App.AgentDefinitionDto")!, 1);
            agents.SetValue(Program.Create("AgentDefinitionDto", "fixture", "Fixture", "favicon",
                "https://bridge-close.invalid/", "Offline fixture", false, "", Array.Empty<string>()), 0);
            store.GetType().GetMethod("Save")!.Invoke(store, new[] { Program.Create("AgentCatalogDto", agents, Array.Empty<string>()) });
            settings.GetType().GetMethod("SaveOpenGames")!.Invoke(settings, new object[] { root, new[] { "Alpha" }, "Alpha" });

            try
            {
                var window = (Window)Service.Assembly.GetType("GameStudio.App.StudioApp")!
                    .GetMethod("CreateMainWindow", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;

                Program.Set(window, "_settings", settings);
                Program.Set(window, "_agentCatalog", store);
                window.Position = new Avalonia.PixelPoint(-3000, 40);
                window.ShowActivated = false;
                var closed = false;
                window.Closed += (_, _) => closed = true;
                window.Show();
                Program.Pump((Task)Program.Field(window, "_startupTask"), 90);
                var project = ((System.Collections.IEnumerable)Program.Field(window, "_projects")).Cast<object>().Single();
                var frame = AgentPagePersistenceChecks.PrepareGameFrame(window, project);
                var core = Core;
                Program.Pump(core.ExecuteScriptAsync(HoldPlan));
                Program.Pump(frame.ExecuteScriptAsync("gameStorage.ready().then(c=>c.save('user','slot-1',{score:101},{expectedRevision:null}));true"));
                var reply = HeldReply(core);
                var path = Path.Combine(workspace, "games", "Alpha", "user", "slot-1.json");
                var drain = (Task)project.GetType().GetProperty("StorageCompletion")!.GetValue(project)!;
                window.Close();
                Wait(() => (bool)Program.Field(window, "_windowClosing"));
                Wait(() => (bool)project.GetType().GetProperty("Closing")!.GetValue(project)!);
                if (closed || drain.IsCompleted || Current == null || File.Exists(path))
                    throw new InvalidOperationException("Close did not wait for the admitted save.");

                Program.Pump(core.ExecuteScriptAsync("window.forwardReply(window.heldReply);true"));
                Wait(() => closed);
                if (Current != null || ContainerCodec.Bridge != null)
                    throw new InvalidOperationException("Window closure left the shared Engine running.");

                var message = JsonSerializer.Deserialize<string>(reply)!;
                using var plan = JsonDocument.Parse(message.Substring(message.IndexOf('|') + 1));
                if (!drain.IsCompletedSuccessfully || File.ReadAllText(path) != plan.RootElement.GetProperty("text").GetString()
                    || File.Exists(path + ".bak"))
                    throw new InvalidOperationException("Close lost or replayed the admitted save.");

                Console.WriteLine("PASS Normal main window close waits for the exact admitted game save, once.");
            }
            finally
            {
                Stop();
            }
        }

        /// <summary>Uses the normal Studio open path so no test planner can conceal a stale binding.</summary>
        private void CheckLifetime(string root)
        {
            var games = Path.Combine(root, "Workspace", "games");
            foreach (var name in new[] { "Metroidvania", "Willowmere" })
            {
                var source = FixtureFolders.GameFile(name);
                var folder = Directory.CreateDirectory(Path.Combine(games, name));
                File.Copy(source, Path.Combine(folder.FullName, "game.html"));
            }

            // Only obstruct this fixture's new profile. Never touch a real browser profile.
            var profile = Path.Combine(root, "Workspace", "browser-data", "engine-bridge");
            var paths = Service.Assembly.GetType("GameStudio.App.BrowserProfilePath")!;
            var fallback = paths.GetMethod("NeedsTemporary", BindingFlags.Static | BindingFlags.NonPublic)!;
            if ((bool)fallback.Invoke(null, new object[] { profile, true })!)
                throw new InvalidOperationException("Run the bridge profile obstruction test from a shorter output path.");

            Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
            using (File.Open(profile, FileMode.CreateNew))
            {
            }

            try
            {
                Service.GetMethod("Start")!.Invoke(null, null);
                var unavailable = Current;
                ExpectUnavailable(Task.Run(() => unavailable.ProcessDocument("format", "{}", CancellationToken.None)));
                Wait(() => Count("Failed") == 4 && Program.Field(unavailable, "_window") == null);
                ExpectUnavailable(Task.Run(() => unavailable.ProcessDocument("format", "{}", CancellationToken.None)));
                Console.WriteLine("PASS Unusable profile fails initial and subsequent requests after bounded retries.");
            }
            finally
            {
                Stop();
                File.Delete(profile);
            }

            Service.GetMethod("Start")!.Invoke(null, null);
            var engines = new List<object>();

            try
            {
                var service = Current;
                var first = Open("Metroidvania");
                var second = Open("Willowmere");
                var other = Records(second);
                var session = Session(second);
                var saved = other.WriteAsync("user", "probe", "{\"score\":7}", null);
                Program.Pump(saved);
                Sample("two-open");
                Crash(Records(first), Path.Combine(games, "Metroidvania"));
                Program.Pump(Core.ExecuteScriptAsync("chrome.webview.postMessage=window.forwardReply;true"));

                foreach (var engine in engines)
                {
                    if (!ReferenceEquals(service, ContainerCodec.Bridge) || !ReferenceEquals(service, Records(engine).UserPlanner)
                        || !ReferenceEquals(service, Session(engine).DataPlanner))
                        throw new InvalidOperationException("An open game lost its original planner.");
                }

                var read = other.ReadAsync("user", "probe");
                Program.Pump(read);
                if (read.Result?.PayloadJson != "{\"score\":7}" || read.Result.Revision != saved.Result.Record!.Revision)
                    throw new InvalidOperationException("Recovery crossed game boundaries.");

                var data = session.WriteAuthoredAsync("recovery", "{\"score\":8}", null);
                Program.Pump(data, 60);
                if (!data.Result.Saved)
                    throw new InvalidOperationException("The second game could not commit Data after recovery.");

                Console.WriteLine("PASS Both games retain their planners, independent User records and working Data saves.");

                var path = Path.Combine(games, "Willowmere", "user", "probe.json");
                var baseline = File.ReadAllBytes(path);
                Program.Pump(Core.ExecuteScriptAsync(HoldPlan));
                var pending = other.WriteAsync("user", "probe", "{\"score\":9}", read.Result.Revision);
                HeldReply(Core);
                if (pending.IsCompleted)
                    throw new InvalidOperationException("The plan was not held at shutdown.");

                Stop();
                Stop();
                ExpectUnavailable(pending);
                if (Current != null || ContainerCodec.Bridge != null || Program.Field(service, "_window") != null
                    || !baseline.SequenceEqual(File.ReadAllBytes(path)) || File.Exists(path + ".bak"))
                    throw new InvalidOperationException("Stopping with a pending plan changed storage or retained a binding.");

                Console.WriteLine("PASS Forced shutdown drops the held save without altering the original or creating a backup.");
            }
            finally
            {
                Stop();
                foreach (var engine in engines)
                    Program.Pump((Task)engine.GetType().GetMethod("CloseAsync")!.Invoke(engine, null)!, 60);
            }

            object Open(string name)
            {
                var type = Service.Assembly.GetType("GameStudio.App.NativeProjectEngine")!;
                var opening = (Task)type.GetMethod("OpenAsync")!.Invoke(null, new object[] { root, name, CancellationToken.None })!;
                Program.Pump(opening, 90);
                var engine = opening.GetType().GetProperty("Result")!.GetValue(opening)!;
                engines.Add(engine);

                return engine;
            }

            static PrivateRecordStore Records(object engine)
                => (PrivateRecordStore)engine.GetType().GetProperty("PrivateRecords")!.GetValue(engine)!;

            static ProjectSession Session(object engine)
                => (ProjectSession)engine.GetType().GetProperty("Session")!.GetValue(engine)!;
        }

        private static void Measure(ProjectSession session, PrivateRecordStore records, string name)
        {
            if (Current == null)
                Start(records);

            session.DataPlanner = Current as IDataSavePlanner
                ?? throw new InvalidOperationException(
                    "Expected an active Data planner.");

            records.UserPlanner = Current as IUserSavePlanner
                ?? throw new InvalidOperationException(
                    "Expected an active User planner.");

            static void Batch(string name, string kind, int count, Action<int> write)
            {
                var elapsed = Stopwatch.StartNew();
                var before = GC.GetTotalAllocatedBytes(true);
                for (var i = 0; i < count; i++)
                {
                    write(i);
                }

                var allocated = GC.GetTotalAllocatedBytes(true) - before;
                Console.WriteLine(JsonSerializer.Serialize(new { name, kind, count, allocated, ms = elapsed.ElapsedMilliseconds }));
            }

            string? revision = null;
            Batch(name, "user", 20, i =>
            {
                var save = records.WriteAsync("user", "probe", "{\"score\":" + i + "}", revision);
                Program.Pump(save, 60);
                revision = save.Result.Record!.Revision;
            });

            Batch(name, "data", 2, i =>
            {
                var save = session.WriteAuthoredAsync("probe" + i, "{\"door\":42}", null);
                Program.Pump(save, 90);
                if (!save.Result.Saved)
                    throw new InvalidOperationException(
                        "Expected a committed Data save.");
            });
        }

        private void Soak(PrivateRecordStore records, bool retention)
        {
            if (retention)
                Collect("baseline");

            string? revision = null;

            var batches = retention
                ? 6
                : 12;

            for (var batch = 1; batch <= batches; batch++)
            {
                for (var step = 0; step < 10; step++)
                {
                    var save = records.WriteAsync("user", "probe", "{\"score\":" + (batch * 10 + step) + "}", revision);
                    Program.Pump(save, 30);
                    revision = save.Result.Record!.Revision;
                    Rebuild(_catalogs[step % _catalogs.Count]);
                }

                Sample("batch-" + batch);
                if (retention)
                    Collect("collected-" + batch);
            }

            if (retention)
                return;

            Program.Pump(Task.Delay(15000), 30);
            Sample("idle-15");
            Program.Pump(Task.Delay(45000), 60);
            Sample("idle-60");
            Program.Pump(Core.CallDevToolsProtocolMethodAsync("HeapProfiler.collectGarbage", "{}"));
            Program.Pump(Task.Delay(3000));
            Sample("diagnostic-gc");
            foreach (var catalog in _catalogs)
                Rebuild(catalog);

            Sample("resume");
        }

        // Diagnostic run only. Never force either collector in production.
        private void Collect(string stage)
        {
            Program.Pump(Core.CallDevToolsProtocolMethodAsync("HeapProfiler.collectGarbage", "{}"));
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            Program.Pump(Task.Delay(500));
            Sample(stage);
        }

        private static void CheckDocumentTools(string path)
        {
            var probe = Task.Run(() =>
            {
                var entry = new GameResourceDto("uid_probe", path, "text/javascript", new[] { "export const value = 1;" });
                var plans = new ModuleValidator().Validate(new[] { entry });
                var bridge = (IGameDocumentBridge)Current;
                var formatted = bridge.ProcessDocument("format", "{ \"x\": -0 }", CancellationToken.None);
                if (plans.Count != 1 || plans[0].Path != path || plans[0].Source != entry.Text
                    || !formatted.EndsWith("\n{\"x\":-0}\n", StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "Unexpected module plan or Data formatting.");
            });

            Program.Pump(probe, 60);
            probe.GetAwaiter().GetResult();
        }

        // Pass record reads through so the deliberately interrupted reply is the save plan.
        private const string HoldPlan =
            "window.forwardReply=chrome.webview.postMessage.bind(chrome.webview);" +
            "chrome.webview.postMessage=text=>{if(text.includes('|{\"action\":\"put\"'))window.heldReply=text;" +
            "else window.forwardReply(text);};true";

        private void Crash(PrivateRecordStore records, string project)
        {
            var html = File.ReadAllText(Path.Combine(project, "game.html"));
            CheckDocumentTools("before.js");
            var probe = html + "<!--reader-probe-->";
            var opening = Task.Run(() => ContainerCodec.Read(probe));
            Program.Pump(opening, 60);
            var core = Core;
            var original = Current;
            var first = records.WriteAsync("user", "probe", "{\"score\":41}", null);
            Program.Pump(first);
            var saved = first.Result.Record!;
            var path = Path.Combine(project, "user", "probe.json");
            var baseline = File.ReadAllText(path);
            var script = core.ExecuteScriptAsync(HoldPlan);
            Program.Pump(script);
            var write = records.WriteAsync("user", "probe", "{\"score\":42}", saved.Revision);
            var oldReply = HeldReply(core);
            if (write.IsCompleted || File.ReadAllText(path) != baseline || File.Exists(path + ".bak"))
                throw new InvalidOperationException(
                    "A pending plan must not touch the save or backup.");

            var renderer = core.Environment.GetProcessInfos().Single(info => info.Kind == CoreWebView2ProcessKind.Renderer);
            if (!_owned.Contains(renderer.ProcessId) || !FixtureProcessJob.Contains(renderer.ProcessId))
                throw new InvalidOperationException(
                    "Expected an isolated renderer in the fixture job.");

            var elapsed = Stopwatch.StartNew();
            using (var process = Process.GetProcessById(renderer.ProcessId))
                process.Kill();

            Wait(() => Count("Failed") == 1 && Program.Field(original, "_transport") == null);
            Console.WriteLine("Renderer failure observed ms=" + elapsed.ElapsedMilliseconds);
            ExpectUnavailable(write);
            var bridge = (IGameDocumentBridge)original;
            ExpectUnavailable(Task.Run(() => bridge.ProcessDocument("format", "{}", CancellationToken.None)));
            ExpectUnavailable(Task.Run(() => bridge.ProcessDocument("validate", "{\"entries\":[]}", CancellationToken.None)));
            ExpectUnavailable(Task.Run(() => ContainerCodec.Read(html + "<!--offline-->")));

            ExpectUnavailable(records.ReadAsync("user", "probe"));
            ExpectUnavailable(records.WriteAsync("user", "offline", "{\"score\":77}", null));
            if (File.Exists(path + ".bak") || File.ReadAllText(path) != baseline)
                throw new InvalidOperationException(
                    "Service loss changed the last-good save.");

            Wait(() => Count("Failed") > 1 || !(bool)Program.Field(original, "_recovering"));
            if (!ReferenceEquals(Current, original) || Count("Failed") != 1)
                throw new InvalidOperationException(
                    "Expected automatic recovery without replay.");

            Console.WriteLine("Automatic recovery including detection ms=" + elapsed.ElapsedMilliseconds);
            // Deliver the retired renderer's reply while the new renderer has a pending request.
            var reopened = Task.Run(() => ContainerCodec.Read(html + "<!--recovered-->"));
            Program.Pump(reopened, 60);
            if (reopened.Result.CatalogJson != opening.Result.CatalogJson)
                throw new InvalidOperationException(
                    "Reader returned a different game after recovery.");

            CheckDocumentTools("after.js");
            var restored = records.ReadAsync("user", "probe");
            Program.Pump(restored);
            if (restored.Result?.Revision != saved.Revision || restored.Result.PayloadJson != saved.PayloadJson)
                throw new InvalidOperationException(
                    "Committed record changed after renderer failure.");

            Console.WriteLine("PASS JavaScript game read, module validation and formatting before and after loss, unavailable offline");
            var fresh = Core;
            Program.Pump(fresh.ExecuteScriptAsync(HoldPlan));
            var next = records.WriteAsync("user", "probe", "{\"score\":43}", saved.Revision);
            var reply = HeldReply(fresh);
            Program.Pump(fresh.ExecuteScriptAsync("window.forwardReply(" + oldReply + ");true"));
            Program.Pump(Task.Delay(250));
            if (next.IsCompleted || File.ReadAllText(path) != baseline)
                throw new InvalidOperationException(
                    "A retired reply completed a new save.");

            Program.Pump(fresh.ExecuteScriptAsync("window.forwardReply(window.heldReply);true"));
            Program.Pump(next);
            var message = JsonSerializer.Deserialize<string>(reply)!;
            using var plan = JsonDocument.Parse(message.Substring(message.IndexOf('|') + 1));
            var final = records.ReadAsync("user", "probe");
            Program.Pump(final);
            if (final.Result?.Revision != next.Result.Record!.Revision || final.Result!.PayloadJson != "{\"score\":43}"
                || File.ReadAllText(path) != plan.RootElement.GetProperty("text").GetString()
                || File.ReadAllText(path + ".bak") != baseline || File.Exists(Path.Combine(project, "user", "offline.json")))
                throw new InvalidOperationException(
                    "Expected exactly the fresh JS plan with its last-good backup.");

            Console.WriteLine("PASS no offline writes, stale reply rejected and returned plan committed exactly");
            Sample("recovered");
        }

        private static string HeldReply(CoreWebView2 core)
        {
            Wait(() =>
            {
                var held = core.ExecuteScriptAsync("typeof window.heldReply === 'string'");
                Program.Pump(held);

                return held.Result == "true";
            });

            var captured = core.ExecuteScriptAsync("window.heldReply");
            Program.Pump(captured);

            return captured.Result;
        }

        private static void ExpectUnavailable(Task operation)
        {
            Wait(() => operation.IsCompleted);
            if (operation.Exception?.GetBaseException() is not IOException)
                throw new InvalidOperationException(
                    "The unavailable planner must fail the save.");
        }

        // Four consecutive idle failures must exhaust the retry budget even if each page loads.
        private void RetryLimit(PrivateRecordStore records, ProjectSession session)
        {
            var service = Current;
            session.DataPlanner = (IDataSavePlanner)service;
            var baseline = session.ReadHistoryAsync();
            Program.Pump(baseline);
            for (var i = 1; i <= 4; i++)
            {
                var old = Program.Field(service, "_transport");
                old.GetType().GetMethod("Stop")!.Invoke(old, null);
                Wait(() => Count("Failed") == i && Program.Field(service, "_transport") == null);
                if (i == 4)
                    break;

                Wait(() => !(bool)Program.Field(service, "_recovering"));
                Sample("idle-restart-" + i);
            }

            var write = records.WriteAsync("user", "offline", "{\"score\":88}", null);
            ExpectUnavailable(write);
            var read = records.ReadAsync("user", "offline");
            Program.Pump(read, 60);
            if (!ReferenceEquals(Current, service) || read.Result != null)
                throw new InvalidOperationException(
                    "A stopped service must never commit offline.");

            ExpectUnavailable(session.WriteAuthoredAsync("offline", "42", null));
            var history = session.ReadHistoryAsync();
            Program.Pump(history);
            if (history.Result.Count != baseline.Result.Count)
                throw new InvalidOperationException(
                    "An unavailable planner changed Data history.");

            Console.WriteLine("PASS idle retries and exhaustion for User and Data");
        }

        private static void ShutdownDuringRecovery()
        {
            var service = Current;
            var old = Program.Field(service, "_transport");
            old.GetType().GetMethod("Stop")!.Invoke(old, null);
            Wait(() => Count("Failed") == 2 && Program.Field(service, "_transport") == null);
            Stop();
            Program.Pump(Task.Delay(2000));
            if (Current != null || Program.Field(service, "_window") != null)
                throw new InvalidOperationException(
                    "A retry recreated the browser after shutdown.");

            Console.WriteLine("PASS shutdown during backoff");
        }

        private static bool Alive(int id)
        {
            try
            {
                using var process = Process.GetProcessById(id);

                return !process.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private void Sample(string stage)
        {
            var heap = Core.CallDevToolsProtocolMethodAsync("Runtime.getHeapUsage", "{}");
            Program.Pump(heap);
            using var json = JsonDocument.Parse(heap.Result);
            using var app = Process.GetCurrentProcess();
            long browser = 0;
            long renderer = 0;
            long resident = 0;
            foreach (var info in Core.Environment.GetProcessInfos())
            {
                if (!FixtureProcessJob.Contains(info.ProcessId))
                    throw new InvalidOperationException(
                        "Unexpected process outside the fixture job.");

                if (_owned.Add(info.ProcessId))
                    Console.WriteLine("WebView " + info.ProcessId + " " + info.Kind);

                using var process = Process.GetProcessById(info.ProcessId);
                browser += process.PrivateMemorySize64;
                resident += process.WorkingSet64;
                if (info.Kind == CoreWebView2ProcessKind.Renderer)
                    renderer += process.PrivateMemorySize64;
            }

            Console.WriteLine(JsonSerializer.Serialize(new
            {
                stage, ms = _clock.ElapsedMilliseconds, browser, renderer, resident,
                native = app.PrivateMemorySize64, managed = GC.GetTotalMemory(false),
                allocated = GC.GetTotalAllocatedBytes(), fullCollections = GC.CollectionCount(GC.MaxGeneration),
                js = json.RootElement.GetProperty("usedSize").GetDouble()
            }));
        }
    }
}
