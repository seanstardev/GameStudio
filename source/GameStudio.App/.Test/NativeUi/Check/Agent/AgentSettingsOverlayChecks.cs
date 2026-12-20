using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class AgentSettingsOverlayChecks
    {
        internal static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "agent-overlay-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(root);
            var store = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));
            var agent = Program.Create("AgentDefinitionDto", "fixture", "Fixture agent", "favicon", "https://agent-overlay.invalid/", "Private fixture", false, "", Array.Empty<string>());
            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            Call(store, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            var catalogPath = Path.Combine(root, "Workspace", "agents.xml");
            var original = File.ReadAllBytes(catalogPath);
            var providers = (Control)Program.Create("AiBrowserTabsView", new Border(), store, Program.Create("AppSettings", Path.Combine(root, "Workspace")));
            var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
            layout.Children.Add(providers);
            var right = new Border();
            Grid.SetColumn(right, 1);
            layout.Children.Add(right);
            var owner = new Window { Content = layout, Width = 1320, Height = 880, ShowActivated = false, Position = new PixelPoint(-2800, 30) };
            owner.Show();

            try
            {
                Call(providers, "OpenManagerForAgent", "fixture");
                Program.Pump(Task.Delay(100));
                var manager = (Control)Program.Field(providers, "_manager");
                var overlay = (Window)Program.Field(providers, "_managerDialog");
                Check(ReferenceEquals(TopLevel.GetTopLevel(manager), overlay) && ReferenceEquals(overlay.Owner, owner), "Same settings editor is hosted in an owned overlay");
                Check(manager.Parent != providers && overlay.Width == owner.ClientSize.Width && overlay.Width > providers.Bounds.Width,
                    "Overlay covers the whole app rather than replacing the left pane");
                Check(overlay.GetVisualDescendants().OfType<Button>().Count(button => AutomationProperties.GetAutomationId(button) == "AgentSettingsClose") == 1,
                    "Existing settings header has one close button without duplicate dialog chrome");
                foreach (var size in new[] { new Size(1320, 880), new Size(800, 650) })
                {
                    owner.Width = size.Width;
                    owner.Height = size.Height;
                    Program.Pump(Task.Delay(100));
                    var surface = (Border)Program.Field(overlay, "_card");
                    Check(Math.Abs(overlay.Width - owner.ClientSize.Width) < 0.1 && Math.Abs(overlay.Height - owner.ClientSize.Height) < 0.1,
                        "Overlay follows owner resizing");
                    Check(surface.Bounds.Width <= overlay.Width - 48 && surface.Bounds.Height <= overlay.Height - 48,
                        "Rounded settings surface stays inside its overlay gutters");
                    var save = manager.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "AgentSettingsSave");
                    var at = save.TranslatePoint(default, overlay)!.Value;
                    Check(at.Y >= 0 && at.Y + save.Bounds.Height <= overlay.Height - 24, "Save footer remains visible at both sizes");
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)overlay.Width, (int)overlay.Height));
                    bitmap.Render(overlay);
                    bitmap.Save(Path.Combine(AppContext.BaseDirectory, "agent-settings-overlay-" + size.Width + ".png"));
                    Call(manager, "SelectTab", Program.Field(manager, "_integrationTab"));
                    Program.Pump(Task.Delay(100));
                    using var integration = new RenderTargetBitmap(new PixelSize((int)overlay.Width, (int)overlay.Height));
                    integration.Render(overlay);
                    integration.Save(Path.Combine(AppContext.BaseDirectory, "agent-patch-format-" + size.Width + ".png"));
                    Call(manager, "SelectTab", Program.Field(manager, "_generalTab"));
                }
                ((TextBox)Program.Field(manager, "_name")).Text = "Unsaved draft";
                Call(manager, "SetSaving", true);
                Escape(overlay);
                Check(ReferenceEquals(Program.Field(providers, "_manager"), manager), "Escape cannot dismiss during a settings save");
                Call(manager, "SetSaving", false);
                Escape(overlay);
                Program.Pump(Task.Delay(80));
                Check(Program.Field(providers, "_manager") == null && File.ReadAllBytes(catalogPath).SequenceEqual(original), "Escape discards the draft without saving");
                Call(providers, "OpenManagerForAgent", "fixture");
                manager = (Control)Program.Field(providers, "_manager");
                Check(((TextBox)Program.Field(manager, "_name")).Text == "Fixture agent", "Reopening receives the committed catalog");
                ((TextBox)Program.Field(manager, "_description")).Text = "Saved through overlay";
                Call(manager, "Save");
                Program.Pump((Task)Call(providers, "WaitForSettingsAsync")!);
                Check(Program.Field(providers, "_manager") == null && XDocument.Load(catalogPath).Descendants("description").Any(item => item.Value == "Saved through overlay"),
                    "Existing Save & close persists and closes the overlay");
                Call(providers, "OpenManagerForAgent", "fixture");
                overlay = (Window)Program.Field(providers, "_managerDialog");
                Call(providers, "CloseBrowsers");
                Check(overlay.IsVisible == false && Program.Field(providers, "_manager") == null, "Provider shutdown disposes its settings overlay");
            }
            finally
            {
                Call(providers, "CloseBrowsers");
                owner.Close();
                FixtureFolders.Delete(root);
            }
        }

        private static object? Call(object target, string name, params object[] args)
            => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(target, args);

        private static void Escape(Window window)
        {
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Program.Pump(Task.Delay(40));
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
