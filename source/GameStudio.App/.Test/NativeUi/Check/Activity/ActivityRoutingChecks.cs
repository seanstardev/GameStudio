using System;
using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading.Tasks;

namespace GameStudio.App.NativeUiTests
{
    internal static class ActivityRoutingChecks
    {
        public static void Run(object main, object providers, object first, object second)
        {
            var assembly = main.GetType().Assembly;
            var actions = assembly.GetType("GameStudio.App.ActivityActionEnum")!;
            var handler = main.GetType().GetMethod("HandleActivityActionAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var browsers = (IDictionary)Program.Field(providers, "_browsers");
            var imports = (IDictionary)Program.Field(main, "_imports");
            var packets = (IDictionary)Program.Field(main, "_packets");
            var owners = (IDictionary)Program.Field(main, "_requestOwners");
            var agent = browsers["claude"]!;
            var sessions = new ArrayList();

            try
            {
                var selected = Add(first, agent, "route-first");
                var other = Add(second, agent, "route-other");
                Program.Set(main, "_activeProject", first);
                Request(first, "route-first", "SelectAgent");
                Check(ReferenceEquals(agent, providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers)), "Activity panel selects the retained request browser");
                Reject(() => Request(second, "route-other", "Cancel"));
                Reject(() => Request(first, "route-other", "Dismiss"));
                Reject(() => Request(first, "route-first", "Dismiss"));
                Reject(() => Request(first, "route-first", "Restart"));
                Check((bool)selected.GetType().GetProperty("IsBusy")!.GetValue(selected)! && (bool)other.GetType().GetProperty("IsBusy")!.GetValue(other)!, "Wrong-game, missing, active-dismiss and active-restart actions preserve listeners");
                Request(first, "route-first", "Cancel");
                Check((bool)selected.GetType().GetProperty("IsBusy")!.GetValue(selected)! == false && (bool)other.GetType().GetProperty("IsBusy")!.GetValue(other)!, "Cancel stops exactly its matching request, leaving another game's request running");
                var replacement = main.GetType().GetMethod("ReplaceCanceledPair", BindingFlags.Instance | BindingFlags.NonPublic)!;
                replacement.Invoke(main, new[] { second, agent, "route-first" });
                Check(((IDictionary)first.GetType().GetProperty("Requests")!.GetValue(first)!).Contains("route-first") == false,
                    "X discards this canceled request before any other game's job can affect it");
                replacement.Invoke(main, new[] { first, agent, "route-first" });
                Check(((IDictionary)first.GetType().GetProperty("Requests")!.GetValue(first)!).Contains("route-first") == false,
                    "A successful same-pair post removes its canceled request and prevents Restart");
                Reject(() => Request(first, "route-first", "Restart"));
                var rejected = Add(first, agent, "route-rejected");
                var model = first.GetType().GetProperty("Activities")!.GetValue(first)!;
                model.GetType().GetMethod("SetState")!.Invoke(model, new object[]
                {
                    "route-rejected", Enum.Parse(assembly.GetType("GameStudio.App.DiffImportPhaseEnum")!, "Rejected"), "Patch rejected"
                });

                Request(first, "", "CancelAll");
                Check((bool)rejected.GetType().GetProperty("IsBusy")!.GetValue(rejected)! == false
                    && (bool)other.GetType().GetProperty("IsBusy")!.GetValue(other)!,
                    "Cancel all stops rejected listening rows and preserves another game's ordinary listener on the same provider");
                var running = Add(first, agent, "route-running");
                Request(first, "", "CancelAll");
                Check((bool)running.GetType().GetProperty("IsBusy")!.GetValue(running)! == false
                    && (bool)other.GetType().GetProperty("IsBusy")!.GetValue(other)!,
                    "Cancel all also stops waiting work only in the selected game");
            }
            finally
            {
                foreach (IDisposable session in sessions)
                    session.Dispose();
                imports.Clear();
                packets.Clear();
                owners.Clear();
            }

            object Add(object project, object browser, string id)
            {
                var packet = Program.Create("ProjectPacketDto", Array.Empty<string>(), "prompt", "instructions", id, "Fixture");
                var request = Program.Create("ProjectRequestModel", browser, packet, "Fixture");
                var files = project.GetType().GetProperty("Files")!.GetValue(project)!;
                var gate = project.GetType().GetProperty("ApplicationGate")!.GetValue(project)!;
                var studio = project.GetType().GetProperty("Browser")!.GetValue(project)!;
                var session = Program.Create("DiffImportSession", browser, studio, files, Program.Create("AppLog", AppContext.BaseDirectory), "Fixture", gate);
                session.GetType().GetField("<IsBusy>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, true);
                sessions.Add(session);
                imports[id] = session;
                packets[id] = packet;
                owners[id] = project;
                ((IDictionary)project.GetType().GetProperty("Requests")!.GetValue(project)!)[id] = request;
                var activities = project.GetType().GetProperty("Activities")!.GetValue(project)!;
                activities.GetType().GetMethod("Begin")!.Invoke(activities, new object[] { id, "Fixture", "Fixture", "A distinct request" });
                var stateEvent = session.GetType().GetEvent("ChangedEvt")!;
                var parameters = stateEvent.EventHandlerType!.GetMethod("Invoke")!.GetParameters();
                var phase = Expression.Parameter(parameters[0].ParameterType);
                var message = Expression.Parameter(typeof(string));

                var update = Expression.Call(Expression.Constant(activities), activities.GetType().GetMethod("SetState")!,
                    Expression.Constant(id), phase, message);

                stateEvent.AddEventHandler(session, Expression.Lambda(stateEvent.EventHandlerType, update, phase, message).Compile());

                return session;
            }

            void Request(object project, string id, string action)
            {
                var projectId = project.GetType().GetProperty("Id")!.GetValue(project)!;
                var command = Program.Create("ActivityActionRequestDto", projectId, id, Enum.Parse(actions, action), null!);
                var task = (Task)handler.Invoke(main, new[] { command })!;
                Program.Pump(task);
            }
        }

        private static void Reject(Action action)
        {
            try
            {
                action();
            }
            catch (InvalidOperationException)
            {
                return;
            }

            throw new InvalidOperationException(
                "Unsafe activity action was admitted.");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
