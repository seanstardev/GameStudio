using System;
using System.Collections;
using System.Reflection;
using System.Threading.Tasks;

namespace GameStudio.App.NativeUiTests
{
    internal static class ProjectAgentSelectionChecks
    {
        private static readonly Assembly AppAssembly = Assembly.Load("GameStudio.App");

        public static void Run(object main, object providers, object first, object second)
        {
            var imports = (IDictionary)Field(main, "_imports");
            var packets = (IDictionary)Field(main, "_packets");
            var owners = (IDictionary)Field(main, "_requestOwners");
            var browsers = (IDictionary)Field(providers, "_browsers");
            providers.GetType().GetMethod("RestoreSelection")!.Invoke(providers, new object[] { "meta-ai" });
            var claude = browsers["claude"]!;
            var gemini = browsers["gemini"]!;
            var meta = browsers["meta-ai"]!;
            var sessions = new ArrayList();

            try
            {
                Add(first, claude, "old", "waiting", 100);
                Add(first, meta, "new", "processing", 200);
                Add(first, gemini, "completed", "succeeded", 300);
                Add(second, gemini, "other-game", "waiting", 400);

                first.GetType().GetProperty("LastAgentId")!.SetValue(first, "claude");
                Activate(first, claude);

                SetActivity(first, "new", "canceled");
                Activate(first, claude);

                SetActivity(first, "old", "failed");
                first.GetType().GetProperty("LastAgentId")!.SetValue(first, "gemini");
                Activate(first, gemini);

                SetActivity(first, "new", "waiting");
                Activate(first, gemini);

                packets["new"] = Create("ProjectPacketDto", Array.Empty<string>(), "prompt", "instructions", "replacement", "Fixture");
                first.GetType().GetProperty("LastAgentId")!.SetValue(first, "claude");
                Activate(first, claude);

                Activate(second, meta);
                Console.WriteLine(
                    "PASS Game activation restores remembered selection regardless of newer running, terminal, other-game or stale activity requests.");
            }
            finally
            {
                foreach (IDisposable session in sessions)
                    session.Dispose();

                imports.Clear();
                packets.Clear();
                owners.Clear();
                foreach (var project in new[] { first, second })
                {
                    var activities = Property(project, "Activities");
                    activities.GetType().GetMethod("Reset")!.Invoke(activities, null);
                    ((IDictionary)Property(project, "Requests")).Clear();
                }
            }

            void Add(object project, object browser, string id, string phase, long started)
            {
                var packet = Create("ProjectPacketDto", Array.Empty<string>(), "prompt", "instructions", id, "Fixture");
                var request = Create("ProjectRequestModel", browser, packet, "Fixture");
                var files = Property(project, "Files");
                var log = Create("AppLog", AppContext.BaseDirectory);

                var session = Create(
                    "DiffImportSession", browser, Property(project, "Browser"), files,
                    log, "Fixture", Property(project, "ApplicationGate"));

                session.GetType().GetField("<IsBusy>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, true);
                sessions.Add(session);
                imports[id] = session;
                packets[id] = packet;
                owners[id] = project;
                ((IDictionary)Property(project, "Requests"))[id] = request;

                var activities = Property(project, "Activities");
                var items = (IDictionary)Field(activities, "_items");
                items[id] = Create("DiffActivityDto", id, "Fixture", "Fixture", "task", phase, started, null!, null!, null!);
                ((IDictionary)Field(activities, "_failureNumbers"))[id] = 0;
            }

            void SetActivity(object project, string id, string phase)
            {
                var type = AppAssembly.GetType("GameStudio.App.DiffImportPhaseEnum")!;
                Property(project, "Activities").GetType().GetMethod("SetState")!.Invoke(
                    Property(project, "Activities"), new[] { id, Enum.Parse(type, phase, true), "fixture" });
            }

            void Activate(object project, object expected)
            {
                var task = (Task)main.GetType().GetMethod("ActivateGameAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, new[] { project })!;
                Program.Pump(task);

                if (ReferenceEquals(Property(providers, "ActiveBrowser"), expected) == false)
                    throw new InvalidOperationException(
                        "Game activation did not restore the expected retained browser selection.");
            }
        }

        private static object Field(object owner, string name)
            => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object Create(string name, params object[] args)
            => Activator.CreateInstance(AppAssembly.GetType("GameStudio.App." + name)!, args)!;
    }
}
