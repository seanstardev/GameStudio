using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace GameStudio.App.NativeUiTests
{
    internal static class AgentSelectionChecks
    {
        public static void Run()
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "agent-selection-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            var settings = Program.Create("AppSettings", Path.Combine(folder, "Workspace"));
            var store = Program.Create("AgentCatalogStore", Path.Combine(folder, "Workspace"));
            Check(Call(settings, "LoadLastAgent") == null, "Legacy settings have no selected agent");
            SaveCatalog(false, false);
            Call(settings, "SaveLastAgent", "second");
            var view = CreateView();

            try
            {
                Check(Selected(view) == "second", "Startup restores the last agent before creating its browser");
                Call(view, "RestoreSelection", "first");
                Call(view, "RestoreSelection", "second");
                Call(view, "RestoreSelection", "first");
                Program.Pump((Task)Call(view, "WaitForSettingsAsync")!);
                Check(Equals(Call(Program.Create("AppSettings", Path.Combine(folder, "Workspace")), "LoadLastAgent"), "first"), "Rapid selection writes preserve the final choice across restart");
                Program.Pump(Task.WhenAll(Task.Run(() => Call(settings, "SaveLastAgent", "second")),
                    Task.Run(() => Call(settings, "SaveAgentAvailability", "first", DateTimeOffset.UtcNow.AddDays(1)))));
                var xml = XDocument.Load(Path.Combine(folder, "Workspace", "settings.xml"));
                Check(xml.Root!.Element("LastAgent")!.Value == "second" && xml.Root.Element("AgentAvailability") != null,
                    "Concurrent selection and availability writes preserve both sections");
            }
            finally
            {
                Call(view, "CloseBrowsers");
            }

            SaveCatalog(false, true);
            VerifyFallback("first", "Disabled saved agent safely falls back");
            Call(settings, "SaveLastAgent", "removed");
            VerifyFallback("first", "Removed saved agent safely falls back");
            SaveCatalog(true, true);
            VerifyFallback("", "All-disabled catalog restores no browser");
            VerifyIcons();

            object CreateView()
            {
                var task = (Task)settings.GetType().Assembly.GetType("GameStudio.App.AiBrowserTabsView")!
                    .GetMethod("CreateAsync")!.Invoke(null, new object[] { new Border(), store, settings, false })!;

                Program.Pump(task);

                return task.GetType().GetProperty("Result")!.GetValue(task)!;
            }

            void VerifyFallback(string expected, string message)
            {
                var restored = CreateView();

                try
                {
                    Check(Selected(restored) == expected, message);
                    Program.Pump((Task)Call(restored, "WaitForSettingsAsync")!);
                }
                finally
                {
                    Call(restored, "CloseBrowsers");
                }
            }

            void SaveCatalog(bool firstDisabled, bool secondDisabled)
            {
                var first = Agent("first", firstDisabled);
                var second = Agent("second", secondDisabled);
                var agents = Array.CreateInstance(first.GetType(), 2);
                agents.SetValue(first, 0);
                agents.SetValue(second, 1);
                Call(store, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            }
        }

        private static object Agent(string id, bool disabled)
            => Program.Create("AgentDefinitionDto", id, id, "favicon", "https://selection.invalid/" + id, "Offline fixture", disabled, "", Array.Empty<string>());

        private static string Selected(object view)
            => (string)view.GetType().GetProperty("SelectedAgentId")!.GetValue(view)!;

        private static void VerifyIcons()
        {
            var source = (Control)Program.Create("SourceContextView");
            var bar = (Control)Program.Create("PostingBarView", source, new Avalonia.Controls.Primitives.ToggleButton());
            var icons = bar.GetType().Assembly.GetType("GameStudio.App.StudioIcons")!;
            Check((string)icons.GetField("Joystick")!.GetRawConstantValue()! != "", "Joypad asset is retained");
            var window = new Window { Width = 920, Height = 70, Content = bar, Position = new PixelPoint(-3000, 40), ShowActivated = false };
            window.Show();

            try
            {
                Program.Pump(Task.Delay(100));
                using var image = new RenderTargetBitmap(new PixelSize((int)bar.Bounds.Width, (int)bar.Bounds.Height));
                image.Render(bar);
                image.Save(Path.Combine(AppContext.BaseDirectory, "upload-icons.png"));
            }
            finally
            {
                window.Close();
            }
        }

        private static object? Call(object owner, string name, params object[] args)
            => owner.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, args);

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
