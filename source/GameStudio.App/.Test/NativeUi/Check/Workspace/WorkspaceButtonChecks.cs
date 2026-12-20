using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class WorkspaceButtonChecks
    {
        internal static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "workspace-button-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var main = (Window)Program.Create("MainWindowView");
            var button = (Button)Program.Field(main, "_choose");
            var files = Program.Create("ProjectFilesProxy", root, true, "Fixture", true);
            var project = Program.Create("ProjectSessionView", files);
            var projects = (IList)Program.Field(main, "_projects");
            var resources = (IDictionary)Program.Field(main, "_resources");
            var selection = Program.Field(main, "_selection");
            object? resource = null;
            var changes = 0;

            button.PropertyChanged += (_, change) =>
            {
                if (change.Property.Name == "IsEnabled")
                    changes++;
            };

            try
            {
                Update();
                Check(button.IsEnabled, "Workspace starts available without opening a picker");
                changes = 0;
                foreach (var field in new[] { "_projectOperation", "_handoffBusy", "_restoringProjects" })
                {
                    Program.Set(main, field, true);
                    Update();
                    Blocked(field);
                    Check(button.IsEnabled, field + " leaves the Workspace button visually steady");
                    Program.Set(main, field, false);
                    Update();
                }
                selection.GetType().GetMethod("Request")!.Invoke(selection, null);
                Program.Pump((Task)selection.GetType().GetMethod("EnterAsync")!.Invoke(selection, null)!);
                Update();
                Blocked("game selection");
                Check(button.IsEnabled, "Game switching keeps the Workspace button steady");
                selection.GetType().GetMethod("Complete")!.Invoke(selection, null);
                projects.Add(project);
                Program.Set(main, "_activeProject", project);
                Program.Set(main, "_projectFiles", files);
                Program.Set(files, "_state", Program.Create("ProjectFileStateDto", Path.Combine(root, "game.html"), "Fixture", true, true));
                var input = (TextBox)Property(project, "Prompt");
                input.Text = "Unposted draft";
                Update();
                var changeRequest = (Button)Program.Field(Program.Field(main, "_postingBar"), "_project");
                Check(changeRequest.IsEffectivelyEnabled, "A draft enables Request changes");
                var pulses = 0;

                changeRequest.PropertyChanged += (_, change) =>
                {
                    if (change.Property.Name == "IsEnabled")
                        pulses++;
                };

                for (var i = 0; i < 5; i++)
                {
                    project.GetType().GetMethod("SetStorageBusy")!.Invoke(project, new object[] { true });
                    Update();
                    Blocked("storage request");
                    project.GetType().GetMethod("SetStorageBusy")!.Invoke(project, new object[] { false });
                    Update();
                }

                Check(pulses == 0 && changeRequest.IsEffectivelyEnabled, $"Request changes stayed steady through five storage cycles ({pulses} transitions)");
                input.Text = "";
                Update();
                Check(changeRequest.IsEnabled == false, "An empty draft still disables Request changes");

                resource = Program.Create("ResourceRequestSession", project, Property(project, "Browser"),
                    new ResourceLibraryStore(Path.Combine(root, "Workspace")), "Fixture", "Private guard check", "instructions",
                    "resource-" + Guid.NewGuid().ToString("N"), Program.Create("AppLog", Path.Combine(root, "Workspace")));

                resources.Add("fixture", resource);
                Program.Set(main, "_ai", Property(project, "Browser"));
                input.Text = "A question for the agent";
                var ask = (Button)Program.Field(Program.Field(main, "_postingBar"), "_plainPrompt");
                Update();
                Check(ask.IsEnabled && changeRequest.IsEnabled, "An idle agent accepts both prompt actions");
                resource.GetType().GetProperty("IsListening")!.SetValue(resource, true);
                Update();
                Check(!ask.IsEnabled && !changeRequest.IsEnabled, "A listening agent blocks both prompt actions");
                resource.GetType().GetProperty("IsListening")!.SetValue(resource, false);
                Update();
                Check(ask.IsEnabled && changeRequest.IsEnabled, "Both prompt actions return when listening stops");
                Program.Set(main, "_ai", null!);
                Program.Set(main, "_activeProject", null!);
                Program.Set(main, "_projectFiles", null!);
                Update();
                Blocked("resource request");
                Check(button.IsEnabled && changes == 0, "Storage, selection, handoff, restoration and resource work cause zero enabled-state changes");
                Program.Pump(Task.Delay(650));
                Check(button.IsEnabled == false && ToolTip.GetTip(button) is string explanation && explanation.Contains("resource request", StringComparison.Ordinal),
                    "A sustained block disables Workspace and explains the resource request");
                Update();
                Check(changes == 1, "Refreshing a sustained block does not pulse Workspace");
                resources.Clear();
                Update();
                Check(button.IsEnabled && changes == 2 && ToolTip.GetTip(button) == null, "Workspace recovers immediately when work ends");
                foreach (var field in new[] { "_starting", "_choosingFolder", "_windowClosing" })
                {
                    Program.Set(main, field, true);
                    Update();
                    Check(button.IsEnabled == false, field + " retains its deliberate lifecycle disablement");
                    Blocked(field);
                    Program.Set(main, field, false);
                }
                Update();
                Check(button.IsEnabled, "Workspace recovers after its own lifecycle operation");
            }
            finally
            {
                resources.Clear();
                projects.Clear();

                try
                {
                    if (resource != null)
                        Program.Pump(((ValueTask)resource.GetType().GetMethod("DisposeAsync")!.Invoke(resource, null)!).AsTask());
                }
                finally
                {
                    ((IDisposable)Property(project, "ActivityPane")).Dispose();
                    Property(project, "Browser").GetType().GetMethod("CloseBrowser")!.Invoke(Property(project, "Browser"), null);
                    ((IDisposable)files).Dispose();
                    Program.Pump((Task)Property(files, "EngineCompletion"));
                    Program.Set(main, "_closeReady", true);
                    main.Close();
                }
            }

            void Update()
                => main.GetType().GetMethod("UpdatePostControls", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, null);

            void Blocked(string reason)
            {
                var before = changes;
                var task = (Task)main.GetType().GetMethod("ChooseFolderAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, null)!;
                Check(task.IsCompletedSuccessfully && changes == before && (bool)Program.Field(main, "_choosingFolder") == (reason == "_choosingFolder"),
                    "Workspace click is rejected before opening a picker during " + reason);
            }
        }

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
