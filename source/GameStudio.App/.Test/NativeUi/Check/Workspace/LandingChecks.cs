using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Content;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class LandingChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "landing-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);

            try
            {
                var template = File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"));
                var workspace = Path.Combine(root, "Workspace");
                var demoFolder = Path.Combine(workspace, "demos", "Sample");
                Directory.CreateDirectory(demoFolder);
                File.WriteAllBytes(Path.Combine(demoFolder, "game.html"), template);
                Directory.CreateDirectory(Path.Combine(workspace, "demos", "Broken"));
                File.WriteAllText(Path.Combine(workspace, "demos", "Broken", "game.html"), "bad html");
                var store = new DemoProjectStore(workspace);
                var demosTask = store.ListAsync();
                Program.Pump(demosTask, 90);
                var demos = demosTask.Result;
                Check(demos.Count == 1 && demos[0].Name == "Sample", "Malformed disk demos do not become dead choices");
                Directory.CreateDirectory(Path.Combine(demoFolder, "user"));
                File.WriteAllText(Path.Combine(demoFolder, "user", "private.json"), "{}");
                Matrix(demos);
                Delivery(root);

                var settings = Program.Create("AppSettings", workspace);
                Call(settings, "SaveOpenGames", root, Array.Empty<string>(), null);
                var window = (Window)Program.Create("MainWindowView");
                window.Width = 1360;
                window.Height = 900;
                window.Position = new PixelPoint(-3000, 30);
                window.ShowActivated = false;
                window.Show();

                try
                {
                    Program.Pump((Task)Program.Field(window, "_startupTask"), 120);
                    Wait(() => Descendants(window, "NewGameCreationView").Any());
                    var landing = (Control)Program.Field(window, "_landing");
                    var logo = landing.GetVisualDescendants().OfType<Image>().First();
                    Check(RenderOptions.GetBitmapInterpolationMode(logo) == BitmapInterpolationMode.HighQuality,
                        "Landing heading logo uses smooth high-quality scaling");
                    Check(landing.IsVisible && window.OwnedWindows.Count == 0, "Empty landing is in-window without another form");
                    Check(((IList)Program.Field(window, "_projects")).Count == 0, "Landing does not create a placeholder session");
                    var tabs = Program.Field(window, "_gameTabs");
                    var actions = (Control)tabs.GetType().GetProperty("Actions")!.GetValue(tabs)!;
                    Check(actions.GetVisualDescendants().OfType<Button>().All(button => button.IsEnabled == false), "Landing disables duplicate New/Open toolbar buttons");
                    Check(((Button)Program.Field(window, "_choose")).IsEnabled, "Workspace remains available on landing");
                    var creation = Descendants(window, "NewGameCreationView").Single();
                    Check(creation.GetVisualDescendants().OfType<Button>().Where(button => AutomationProperties.GetAutomationId(button) == "NewGameCancel")
                        .All(button => button.IsVisible == false), "Mandatory root has no Back/Cancel exit");
                    Save(window, "landing-first-use.png");
                    Click(creation.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NewGameFresh"));
                    Program.Pump(Task.Delay(100));
                    Check(creation.Bounds.Width <= 620 && window.OwnedWindows.Count == 0,
                        "Landing reuses the compact naming step without another form");
                    Click(creation.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NewGameBack"));
                    Program.Pump(Task.Delay(100));
                    Click(creation.GetVisualDescendants().OfType<Button>().Single(button => button.GetType().Name == "OpenGameItemView"));
                    Program.Pump(Task.Delay(100));
                    Check((bool)creation.GetType().GetProperty("IsNaming")!.GetValue(creation)!
                        && ((IList)Program.Field(window, "_projects")).Count == 0
                        && Directory.Exists(Path.Combine(workspace, "games", "Sample")) == false,
                        "Selecting a demo opens naming without creating a game");
                    var demoName = creation.GetVisualDescendants().OfType<TextBox>().Single(input => AutomationProperties.GetAutomationId(input) == "NativeNewGameName");
                    Check(demoName.Text == "Sample", "Demo naming suggests its available name");
                    demoName.Text = "Sample";
                    Click(creation.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NativeNewGameCreate"));
                    Wait(() => ((IList)Program.Field(window, "_projects")).Count == 1, 120);
                    Wait(() => ((Control)Program.Field(window, "_workspaceSurface")).IsVisible, 120);
                    Check(landing.IsVisible == false, "Successful demo creation leaves landing");
                    var project = Program.Field(window, "_activeProject");
                    Check((string)project.GetType().GetProperty("Name")!.GetValue(project)! == "Sample", "First demo copy uses its available name");
                    var game = Path.Combine(workspace, "games", "Sample", "game.html");
                    Check(Directory.Exists(Path.Combine(workspace, "games", "Sample", "user")) == false,
                        "Demo private data is never copied into a personal project");
                    var personal = File.ReadAllBytes(game);

                    var compare = Task.Run(() =>
                    {
                        var source = ContainerCodec.Read(System.Text.Encoding.UTF8.GetString(template));
                        var copy = ContainerCodec.Read(System.Text.Encoding.UTF8.GetString(personal));

                        var expected = System.Text.Json.Nodes.JsonNode.Parse(source.CatalogJson)!;
                        expected["gameUid"] = copy.GameUid;
                        var rebuilt = ContainerCodec.Write(ContainerCodec.ReadCatalog(expected.ToJsonString()));

                        return source.GameUid != copy.GameUid && rebuilt == System.Text.Encoding.UTF8.GetString(personal);
                    });

                    Program.Pump(compare, 60);
                    Check(compare.Result, "Demo copy has a fresh identity and preserves the source catalog");
                    var baseline = File.ReadAllBytes(Path.Combine(workspace, "games", "Sample", "state", "base.html"));
                    Check(GameArchive.Expand(baseline).SequenceEqual(personal), "Demo copy has the ordinary exact history baseline");
                    Check(Directory.GetFiles(Path.Combine(workspace, "games", "Sample"), "*.xml", SearchOption.AllDirectories)
                        .All(path => File.ReadAllText(path).Contains("origin=\"empty\"", StringComparison.Ordinal) == false), "Developed demo is not marked as a blank creation task");
                    Program.Pump((Task)Call(window, "RemoveGameAsync", project)!, 120);
                    Wait(() => Descendants(window, "OpenGameListView").Any());
                    Check(((Control)Program.Field(window, "_landing")).IsVisible, "Last-game close returns to the personal-game landing list");
                    Save(window, "landing-returning.png");
                    foreach (var dismissal in new[] { "X", "backdrop", "Back" })
                    {
                        var previousList = Descendants(window, "OpenGameListView").Single();
                        Click(window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "LandingNewGame"));
                        Wait(() => window.OwnedWindows.Any(dialog => dialog.IsVisible));
                        var dialog = window.OwnedWindows.First(item => item.IsVisible);
                        var nested = Descendants(dialog, "NewGameCreationView").Single();
                        Click(nested.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NewGameFresh"));
                        ((TextBox)Program.Field(nested, "_name")).Text = "A draft to leave behind";
                        Click(nested.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NewGameBack"));
                        if (dismissal == "X")
                            Click((Button)Program.Field(dialog, "_close"));
                        else if (dismissal == "Back")
                            Click(nested.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NewGameCancel"));
                        else
                        {
                            var backdrop = (Control)dialog.Content!;
                            var pointer = new Avalonia.Input.Pointer(23, Avalonia.Input.PointerType.Mouse, true);
                            backdrop.RaiseEvent(new Avalonia.Input.PointerPressedEventArgs(backdrop, pointer, dialog, new Point(1, 1), 0,
                                new Avalonia.Input.PointerPointProperties(Avalonia.Input.RawInputModifiers.LeftMouseButton, Avalonia.Input.PointerUpdateKind.LeftButtonPressed),
                                Avalonia.Input.KeyModifiers.None, 1));
                        }
                        Wait(() => (bool)Program.Field(window, "_nativeGameDialogOpen") == false);
                        Wait(() => Descendants(window, "OpenGameListView").Any(list => ReferenceEquals(list, previousList) == false));
                        Check(landing.IsVisible, dismissal + " returns from nested creation to landing despite a retained name draft");
                    }
                    Program.Pump((Task)Call(window, "CreateDemoGameAsync", root, demos[0], "My Sample", new Progress<string>())!, 120);
                    Check(File.Exists(Path.Combine(workspace, "games", "My Sample", "game.html")),
                        "Demo creation uses the explicitly chosen personal game name");
                    Check(File.ReadAllBytes(Path.Combine(demoFolder, "game.html")).SequenceEqual(template),
                        "Demo creation never modifies its source");
                    var collisionRejected = false;

                    try
                    {
                        Program.Pump(store.CreateAsync(demos[0], "Sample"), 90);
                    }
                    catch (IOException)
                    {
                        collisionRejected = true;
                    }
                    Check(collisionRejected && File.ReadAllBytes(game).SequenceEqual(personal),
                        "Destination collision is rejected without replacing an existing game");
                    File.AppendAllText(Path.Combine(demoFolder, "game.html"), "\n");
                    var staleRejected = false;

                    try
                    {
                        Program.Pump(store.CreateAsync(demos[0], "Stale input"), 90);
                    }
                    catch (IOException)
                    {
                        staleRejected = true;
                    }
                    Check(staleRejected && Directory.Exists(Path.Combine(workspace, "games", "Stale input")) == false,
                        "Changed demo bytes are rejected before project publication");
                }
                finally
                {
                    window.Close();
                    Wait(() => (bool)Program.Field(window, "_closeReady"), 120);
                }
            }
            finally
            {
                FixtureFolders.Delete(root);
            }
        }

        private static void Matrix(IReadOnlyList<DemoGameDto> demos)
        {
            var app = Assembly.Load("GameStudio.App");
            var infoType = app.GetType("GameStudio.App.ProjectInfoDto")!;
            var bitmapMap = new Dictionary<string, Bitmap>();

            var file = (ResourceFileDto)Activator.CreateInstance(typeof(ResourceFileDto), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { "game.html", "game.html", 20L, "text/html" }, null)!;

            var resource = (ResourceBundleDto)Activator.CreateInstance(typeof(ResourceBundleDto), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { "fixture", "Prototype", "", "", DateTimeOffset.UtcNow, "", "Global", new[] { file }, false }, null)!;

            for (var projects = 0; projects <= 1; projects++)
            {
                for (var resources = 0; resources <= 1; resources++)
                {
                    var entries = Array.CreateInstance(infoType, projects);
                    if (projects > 0)
                        entries.SetValue(Program.Create("ProjectInfoDto", "Personal game", DateTime.UtcNow, DateTime.UtcNow, 100L), 0);

                    var view = (Control)Program.Create("NewGameCreationView", entries, bitmapMap,
                        resources == 0
                            ? Array.Empty<ResourceBundleDto>()
                            : new[] { resource }, demos, bitmapMap);

                    var host = new Window { FontFamily = new FontFamily("Segoe UI"), Width = 1440, Height = 900, Position = new PixelPoint(-3000, 30), Content = view, ShowActivated = false };
                    host.Show();
                    Program.Pump(Task.Delay(80));

                    try
                    {
                        var panels = ((IEnumerable)Program.Field(view, "_panels")).Cast<Border?>().Where(panel => panel?.IsVisible == true).ToArray();

                        var expected = projects == 0 && resources == 0
                            ? 3
                            : 4;

                        Check(panels.Length == expected, "Scenario " + projects + "/" + resources + " shows " + expected + " cards");
                        Check(panels.All(panel => panel!.Bounds.Width > 200), "Scenario cards use available width without empty slots");
                        CheckCardHeadings(view, expected);
                        CheckCardLayout(view);
                        Save(host, "landing-choices-" + projects + "-" + resources + ".png");
                        if (projects > 0 && resources > 0)
                        {
                            Check((int)Program.Field(view, "_selected") == -1, "Chooser begins without a default source or first-item selection");
                            Call(view, "PreferDemos");
                            Check(((Border[])Program.Field(view, "_panels"))[4].IsVisible && ((Border[])Program.Field(view, "_panels"))[1].IsVisible == false
                                && (int)Program.Field(view, "_selected") == -1, "Landing preference opens Demos without selecting an item");
                            Click(view.GetVisualDescendants().OfType<Button>().First(button => button.Content is string text && text == "Games" && button.IsEffectivelyVisible));
                            Click(view.GetVisualDescendants().OfType<Button>().Single(button => button.GetType().Name == "OpenGameItemView" && button.IsEffectivelyVisible));
                            Check((bool)view.GetType().GetProperty("IsNaming")!.GetValue(view)!, "Existing game selection enters naming");
                            Click(view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NewGameBack"));
                            var switcher = view.GetVisualDescendants().OfType<Button>().First(button => button.Content is string text && text == "Demos" && button.IsEffectivelyVisible);
                            Click(switcher);
                            Program.Pump(Task.Delay(50));
                            var all = ((IEnumerable)Program.Field(view, "_panels")).Cast<Border?>().ToArray();
                            Check(all[1]!.IsVisible == false && all[4]!.IsVisible, "Games/Demos selector swaps the full source card");
                            Check((int)Program.Field(view, "_selected") == -1 && Program.Field(view, "_baseGame") == null
                                && ((TextBlock)Program.Field(view, "_summary")).Text == "Choose a starting point for your new game.",
                                "Switching to Demos clears the previous game choice and footer without selecting a demo");
                            view.GetType().GetEvent("DemoRequestedEvt")!.AddEventHandler(view,
                                (Func<DemoGameDto, string, Task>)((_, _) => throw new InvalidOperationException("A demo row must not create a project.")));
                            Click(view.GetVisualDescendants().OfType<Button>().Single(button => button.GetType().Name == "OpenGameItemView" && button.IsEffectivelyVisible));
                            Check((bool)view.GetType().GetProperty("IsNaming")!.GetValue(view)!, "A demo row enters naming without calling creation");
                            Click(view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NewGameBack"));
                            Click(view.GetVisualDescendants().OfType<Button>().First(button => button.Content is string text && text == "Games" && button.IsEffectivelyVisible));
                            Check((int)Program.Field(view, "_selected") == -1 && Program.Field(view, "_baseGame") == null && Program.Field(view, "_demo") == null,
                                "Returning to Games does not remember or auto-select its first item");
                            Click(view.GetVisualDescendants().OfType<Button>().First(button => button.Content is string text && text == "Demos" && button.IsEffectivelyVisible));
                            Program.Pump(Task.Delay(60));
                            CheckCardHeadings(view, expected);
                            Save(host, "landing-demo-selector.png");
                        }
                        host.Width = 760;
                        Program.Pump(Task.Delay(80));
                        CheckCardLayout(view);
                        Save(host, "landing-narrow-" + projects + "-" + resources + ".png");
                        Check(view.Bounds.Width < 800, "Shared choices adapt at narrow width");
                    }
                    finally
                    {
                        host.Close();
                    }
                }
            }
        }

        public static void RestoreMenu()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "restore-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var content = new ContentStore(root, ContentPolicyEnum.Installed);
            var window = (Window)Program.Create("MainWindowView");
            window.Position = new PixelPoint(-3000, 30);
            window.ShowActivated = false;
            window.Show();

            try
            {
                Program.Pump((Task)Program.Field(window, "_startupTask"), 120);
                Wait(() => Descendants(window, "NewGameCreationView").Any());
                var menu = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "StudioMenu");
                var flyout = (Flyout)menu.Flyout!;

                var restore = ((StackPanel)flyout.Content!).Children.OfType<Button>()
                    .Single(b => AutomationProperties.GetAutomationId(b) == "StudioMenuRestoreDemos");

                var folder = Path.Combine(content.Folders.Workspace, "demos");
                var supplied = Directory.GetDirectories(folder);
                Check(!restore.IsVisible && !content.HasMissingDemos(), "Restore hidden with complete or empty demo collection");
                if (supplied.Length == 0)
                    return;

                var removed = supplied.First();
                var game = File.ReadAllBytes(Path.Combine(removed, "game.html"));
                var snap = File.ReadAllBytes(Path.Combine(removed, "snap.png"));
                File.Delete(Path.Combine(removed, "game.html"));
                File.Delete(Path.Combine(removed, "snap.png"));
                Directory.Delete(removed);
                flyout.ShowAt(menu);
                Wait(() => restore.IsEffectivelyVisible && restore.Bounds.Width > 0);
                Click(restore);
                Wait(() => restore.IsEnabled && !content.HasMissingDemos());
                Check(File.ReadAllBytes(Path.Combine(removed, "game.html")).SequenceEqual(game)
                    && File.ReadAllBytes(Path.Combine(removed, "snap.png")).SequenceEqual(snap), "Menu restores both exact demo files");
                Wait(() => Descendants(window, "NewGameCreationView").Any());
                flyout.ShowAt(menu);
                Wait(() => !restore.IsVisible);
                flyout.Hide();
            }
            finally
            {
                window.Close();
                Wait(() => (bool)Program.Field(window, "_closeReady"), 120);
                FixtureFolders.Delete(root);
            }
        }

        private static string DemoIdentity(byte[] bytes)
            => ContainerCodec.Read(System.Text.Encoding.UTF8.GetString(bytes)).GameUid;

        private static void Delivery(string root)
        {
            var installedRoot = Path.Combine(root, "installed");
            Directory.CreateDirectory(installedRoot);
            var content = new ContentStore(installedRoot, ContentPolicyEnum.Installed);
            Program.Pump(content.InitializeAsync(), 120);
            Program.Pump(content.DeliverDemosAsync(null, DemoIdentity), 120);
            var folder = Path.Combine(installedRoot, "Workspace", "demos");
            var demos = Directory.GetDirectories(folder);
            Check(demos.All(demo => File.Exists(Path.Combine(demo, "game.html"))
                && Directory.GetFiles(demo).All(file => Path.GetFileName(file) is "game.html" or "snap.png")),
                "Installed demos always contain the game and only the optional approved preview");
            if (demos.Length == 0)
                return;

            var removed = demos[0];
            File.Delete(Path.Combine(removed, "game.html"));
            File.Delete(Path.Combine(removed, "snap.png"));
            Directory.Delete(removed);
            Program.Pump(content.DeliverDemosAsync(content.DemoVersion, DemoIdentity), 120);
            Check(Directory.Exists(removed) == false, "Ordinary startup does not resurrect deleted demos");
            Program.Pump(content.DeliverDemosAsync("older-version", DemoIdentity), 120);
            Check(Directory.Exists(removed), "A changed package may deliver a deleted demo again");
        }

        private static IEnumerable<Control> Descendants(Control root, string name)
            => root.GetVisualDescendants().OfType<Control>().Where(control => control.GetType().Name == name);

        private static object? Call(object owner, string name, params object?[] args)
            => owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(owner, args);

        private static void Click(Button button)
            => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        private static void Wait(Func<bool> condition, int seconds = 30)
        {
            for (var attempt = 0; attempt < seconds * 50 && condition() == false; attempt++)
                Program.Pump(Task.Delay(20));

            Check(condition(), "Expected UI state reached");
        }

        private static void Save(Control control, string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)control.Bounds.Width, (int)control.Bounds.Height));
            image.Render(control);
            image.Save(Path.Combine(AppContext.BaseDirectory, name));
        }

        private static void CheckCardLayout(Control view)
        {
            var description = view.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Import a Game Studio game or an HTML prototype.");
            Check(description.Bounds.Height >= description.TextLayout.Height - 1, "Import HTML description fits its heading");
            var games = view.GetVisualDescendants().OfType<Button>().SingleOrDefault(button => button.Content is "Games" && button.IsEffectivelyVisible);
            if (games == null)
                return;

            var demos = view.GetVisualDescendants().OfType<Button>().Single(button => button.Content is "Demos" && button.IsEffectivelyVisible);

            var list = view.GetVisualDescendants().OfType<Control>().Single(control => control.IsEffectivelyVisible
                && (AutomationProperties.GetAutomationId(control) == "NewGamePanelContent-1"
                    || control is TextBox { Watermark: "Search demos" }));

            var start = games.TranslatePoint(default, list)!.Value;
            var end = demos.TranslatePoint(new Point(demos.Bounds.Width, demos.Bounds.Height), list)!.Value;
            Check(Math.Abs(start.X - 4) <= 1 && Math.Abs(end.X - list.Bounds.Width + 4) <= 1 && Math.Abs(end.Y + 14) <= 1,
                "Games and Demos span the active source list");
        }

        private static void CheckCardHeadings(Control view, int expected)
        {
            var rows = view.GetVisualDescendants().OfType<StackPanel>().Where(row => row.IsEffectivelyVisible
                && AutomationProperties.GetAutomationId(row)?.StartsWith("NewGameCardHeading-", StringComparison.Ordinal) == true).ToArray();

            Check(rows.Length == expected, "Every visible starting point has a heading");
            var baselines = new List<double>();
            var centres = new List<double>();
            foreach (var row in rows)
            {
                var caption = row.Children.OfType<TextBlock>().Single();
                var icon = row.Children.OfType<Viewbox>().Single();
                var baseline = (double)caption.GetType().GetProperty("RenderedBaseline")!.GetValue(caption)!;
                baselines.Add(caption.TranslatePoint(new Point(0, baseline), view)!.Value.Y);
                centres.Add(icon.TranslatePoint(new Point(0, icon.Bounds.Height / 2), view)!.Value.Y);
            }
            Check(baselines.Max() - baselines.Min() <= 0.5 && centres.Max() - centres.Min() <= 0.5,
                "All starting-point icons and title baselines align across the row");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
