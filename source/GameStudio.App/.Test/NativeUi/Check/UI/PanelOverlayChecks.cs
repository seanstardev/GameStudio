using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace GameStudio.App.NativeUiTests
{
    internal static class PanelOverlayChecks
    {
        public static void Run()
        {
            var rootPath = Path.Combine(AppContext.BaseDirectory, "panel-overlay-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(rootPath);
            var template = File.ReadAllBytes(Path.Combine(rootPath, "Data", "Template", "game-template.html"));
            var workspace = new GameStudio.Engine.ProjectWorkspace(Path.Combine(rootPath, "Workspace"));
            Program.Pump(workspace.CreateAsync("Fixture", template));
            var settings = Program.Create("AppSettings", Path.Combine(rootPath, "Workspace"));

            FixtureFolders.Use(rootPath);
            settings.GetType().GetMethod("SaveOpenGames")!.Invoke(settings, new object[] { rootPath, new[] { "Fixture" }, "Fixture" });
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(rootPath, "Workspace"));
            var agent = Program.Create("AgentDefinitionDto", "fixture", "Offline", "favicon", "https://workspace.invalid/", "No provider loaded", true, "", Array.Empty<string>());
            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            catalog.GetType().GetMethod("Save")!.Invoke(catalog, new[] { Program.Create("AgentCatalogDto", agents, Array.Empty<string>()) });
            var window = (Window)Program.Create("MainWindowView");
            Program.Set(window, "_settings", settings);
            Program.Set(window, "_agentCatalog", catalog);
            window.Position = new PixelPoint(-2900, 40);
            window.ShowActivated = false;

            try
            {
                window.Show();
                Program.Pump((Task)Program.Field(window, "_startupTask"), 60);
                var project = Program.Field(window, "_activeProject");
                var browser = (Control)project.GetType().GetProperty("Browser")!.GetValue(project)!;
                var frame = (Control)project.GetType().GetProperty("GameFrame")!.GetValue(project)!;
                var width = frame.Bounds.Width;
                var side = (Control)Program.Field(window, "_sidePanels");
                var browsers = (Control)Program.Field(window, "_browsers");
                var tabs = (Control)Program.Field(window, "_gameTabs");
                var toolbar = (Control)Program.Field(window, "_toolbarFrame");
                var toggle = window.GetType().GetMethod("TogglePanelDock", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                for (var cycle = 0; cycle < 3; cycle++)
                {
                    toggle.Invoke(window, null);
                    Program.Pump(Task.Delay(150));
                    if (TopLevel.GetTopLevel(side) != window || Math.Abs(side.Bounds.Height - browsers.Bounds.Height) > 1
                        || Math.Abs(frame.Bounds.Width - width) > 1)
                        throw new Exception("Panel must stay in the main window, span the app content and preserve game width.");
                    if (side.TranslatePoint(default, window)!.Value.Y > tabs.TranslatePoint(default, window)!.Value.Y
                        || side.TranslatePoint(default, window)!.Value.Y < toolbar.Bounds.Bottom)
                        throw new Exception("Overlay must cover game tabs while leaving the top toolbar uncovered.");
                    if ((double)Program.Field(browser, "_rightOcclusion") < 100 || FrameGeometryChecks.HasRightOcclusion(browser) == false)
                        throw new Exception("The covered WebView strip must be removed from the native hit/render region.");

                    if (FrameGeometryChecks.HasRightOcclusion(browser, true) == false)
                        throw new Exception("The Avalonia native holder must also exclude the covered strip.");

                    var previousWidth = window.Width;
                    window.Width = 1000;
                    Program.Pump(Task.Delay(100));
                    if (FrameGeometryChecks.HasRightOcclusion(browser) == false || FrameGeometryChecks.HasRightOcclusion(browser, true) == false)
                        throw new Exception("Resize must keep both native clipping layers aligned.");
                    window.Width = previousWidth;
                    Program.Pump(Task.Delay(100));

                    using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                    image.Render(window);
                    image.Save(System.IO.Path.Combine(AppContext.BaseDirectory, "panel-overlay-trial.png"));
                    toggle.Invoke(window, null);
                    Program.Pump(Task.Delay(100));
                    if (side.IsVisible || (double)Program.Field(browser, "_rightOcclusion") != 0
                        || FrameGeometryChecks.HasRightOcclusion(browser) || FrameGeometryChecks.HasRightOcclusion(browser, true))
                        throw new Exception("Returning to bottom must restore the complete native viewport.");
                }
                Console.WriteLine("PASS In-window overlay spans below the toolbar over game tabs, keeps game width, clips the covered native strip, and restores it on return.");
            }
            finally
            {
                window.Close();
                Program.Pump(Task.Delay(100));
            }
        }
    }
}
