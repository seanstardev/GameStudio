using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class NewGameViewChecks
    {
        public static void Run(string? publishedPath = null)
        {
            var app = Assembly.Load("GameStudio.App");
            SaveIconPreview(app);
            var projects = SampleGames(app);
            var resource = CreateResource();

            var owner = new Window { Width = 1840, Height = 1000, Position = new PixelPoint(-3000, 30), ShowActivated = false, Background = Brushes.DarkSlateGray };
            owner.Show();
            var count = 0;
            string? created = null;
            var completion = new TaskCompletionSource<bool>();

            Task Create(string name)
            {
                count++;
                created = name;
                if (count == 1)
                    throw new InvalidOperationException(
                        "That game name is already in use. Choose another name.");

                return completion.Task;
            }

            var task = (Task)app.GetType("GameStudio.App.GameWorkspaceDialogs")!.GetMethod("NewWithSourcesAsync")!
                .Invoke(null, new object[] { owner, (Func<string, Task>)Create, projects, Enumerable.Repeat(resource, 12).ToArray() })!;

            try
            {
                Until(() => owner.OwnedWindows.Any());
                var dialog = owner.OwnedWindows.Single();
                Until(() => dialog.GetVisualDescendants().OfType<TextBox>().Any(item => Id(item) == "NativeNewGameName"));
                var name = Find<TextBox>(dialog, "NativeNewGameName");
                var create = Find<Button>(dialog, "NativeNewGameCreate");
                var choices = Find<Grid>(dialog, "NewGameChoices");
                var back = Find<Button>(dialog, "NewGameBack");
                var upload = Find<Button>(dialog, "NewGameImportHtml");
                Until(() => upload.Bounds.Height > 0);
                Check(upload.Content is StackPanel prototype && prototype.Children.Count == 3
                    && prototype.Children[1] is TextBlock { Text: "Your HTML file" }
                    && !upload.GetVisualDescendants().OfType<Button>().Any()
                    && upload.Bounds.Width > 0 && upload.Bounds.Height >= 248
                    && upload.VerticalAlignment == VerticalAlignment.Stretch,
                    "The Import HTML body is one full-size action");
                Check(name.IsEffectivelyVisible == false && create.IsVisible == false && choices.IsEffectivelyVisible,
                    "Starting points appear before naming or creation controls");
                var creation = Find<Grid>(dialog, "NewGameCreation");
                var routes = choices.Children.OfType<Border>().ToArray();
                Check((int)Program.Field(creation, "_selected") == -1
                    && routes.All(route => route.Background?.ToString() == routes[0].Background?.ToString()
                        && route.BorderBrush?.ToString() == routes[0].BorderBrush?.ToString())
                    && create.IsEnabled == false,
                    "A newly opened New game view has no selected or highlighted route");
                Check(((Grid)Program.Field(creation, "_footer")).IsVisible == false,
                    "Normal New game has no redundant starting-point footer");
                using (var initial = new RenderTargetBitmap(new PixelSize((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height)))
                {
                    initial.Render(dialog);
                    initial.Save(Path.Combine(AppContext.BaseDirectory, "new-game-initial-unselected.png"));
                }
                Check(choices.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Coming soon") == false
                    && choices.GetVisualDescendants().OfType<TextBlock>().Count(text => text.Text == "Preview to choose") == 1
                    && choices.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Choose a file"),
                    "Only the resource route promises a preview before file inspection");
                CheckGameImport(dialog, creation, create, back, name, publishedPath);
                Find<Button>(dialog, "NewGameFresh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(80));
                Check(name.IsEffectivelyVisible && back.IsVisible && choices.IsEffectivelyVisible == false && count == 0,
                    "Choosing Start fresh opens naming without creating anything");
                Check(create.IsEnabled == false, "An empty name cannot create a game");
                name.Text = "My next game";
                Until(() => create.IsEnabled);
                Check(create.IsEnabled, "Naming the empty game enables its existing creation action");
                ((Button)Program.Field(dialog, "_close")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(180));
                Check(dialog.IsVisible, "Ordinary New game still guards X dismissal of a name draft");
                back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(80));
                Check(name.Text == "My next game" && choices.IsEffectivelyVisible && create.IsVisible == false
                    && (int)Program.Field(creation, "_selected") == 0,
                    "Back preserves the name and explicit starting-point selection without creating a game");
                Check(dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Orbit racer"), "Global HTML resources appear as real selectable metadata");
                Until(() => Find<Border>(dialog, "NewGameRoute-2").GetVisualDescendants().OfType<Image>().Any());
                Check(true, "New game resource rows display the saved preview thumbnail");
                Check(dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "More ways to start are on the way") == false,
                    "The starting-point heading has no redundant coming-soon caption");
                foreach (var id in new[] { "NewGamePanelContent-0Rail", "NewGamePanelContent-1Rail", "NewGamePanelContent-2Rail", "NewGamePanelContent-3Rail" })
                {
                    var rail = Find<ScrollBar>(dialog, id);
                    Check(rail.Orientation == Orientation.Vertical && rail.Width == 6,
                        "Mini-view uses the shared thin vertical rail: " + id);
                }

                foreach (var size in new[] { new Size(1840, 1000), new Size(1500, 900), new Size(1280, 800), new Size(900, 700), new Size(900, 520), new Size(600, 700) })
                {
                    owner.Width = size.Width;
                    owner.Height = size.Height;
                    Program.Pump(Task.Delay(140));
                    var surface = Find<Border>(dialog, "GameDialogSurface");
                    var cancel = Find<Button>(dialog, "NewGameCancel");
                    Check(surface.Bounds.Width <= owner.ClientSize.Width - 45 && surface.Bounds.Height <= owner.ClientSize.Height - 45,
                        "Overlay stays in owner bounds at " + size);
                    Check(cancel.IsEffectivelyVisible == false && name.IsEffectivelyVisible == false
                        && Math.Abs(choices.TranslatePoint(default, creation)!.Value.Y + choices.Bounds.Height - creation.Bounds.Height) <= 1,
                        "Starting points use the entire height without Back or naming at " + size);
                    Check(choices.Bounds.Width > 0 && choices.Bounds.Height > 0, "Starting-point area remains usable at " + size);
                    Check(dialog.GetVisualDescendants().OfType<ScrollBar>().Any(item => Id(item) == "NewGameChoicesRail") == false,
                        "The page-level starting-point scrollbar is absent at " + size);
                    foreach (var panel in choices.Children.OfType<Border>())
                    {
                        Check(panel.Bounds.Bottom <= choices.Bounds.Height + 1 && panel.Bounds.Right <= choices.Bounds.Width + 1,
                            "Each mini view fits the starting-point area at " + size);
                    }
                    if (size.Width == 900 && size.Height == 520)
                    {
                        var rail = Find<ScrollBar>(dialog, "NewGamePanelContent-0Rail");
                        Check(rail.IsVisible && rail.Bounds.Width == 6, "Short mini views show a six-DIP internal scrollbar");
                        rail.Value = rail.Maximum / 2;
                        Program.Pump(Task.Delay(30));
                        Check(Find<ScrollViewer>(dialog, "NewGamePanelContent-0").Offset.Y > 0, "The thin rail scrolls only its mini-view content");
                        rail.Value = 0;
                    }
                    if (size.Width == 1840)
                    {
                        Check(Find<ScrollViewer>(dialog, "NewGamePanelContent-1").Viewport.Height >= 3 * 86 + 16,
                            "The wide game list has room for at least three complete cards");
                        Check(Find<ScrollViewer>(dialog, "NewGamePanelContent-2").Viewport.Height >= 3 * 86 + 16,
                            "The wide HTML resource list has room for at least three complete cards");
                    }
                    if (size.Width >= 1280)
                        CheckListScrolling(dialog);

                    foreach (var control in dialog.GetVisualDescendants().OfType<Control>())
                        control.InvalidateVisual();
                    dialog.InvalidateVisual();
                    Program.Pump(Task.Delay(150));

                    using var render = new RenderTargetBitmap(new PixelSize((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height));
                    render.Render(dialog);
                    render.Save(Path.Combine(AppContext.BaseDirectory, "new-game-" + size.Width + "-" + size.Height + ".png"));
                }

                owner.Width = 1840;
                owner.Height = 1000;
                Program.Pump(Task.Delay(100));
                var game = dialog.GetVisualDescendants().OfType<Button>().FirstOrDefault(item => Id(item)?.StartsWith("OpenGameItem-", StringComparison.Ordinal) == true);
                if (game != null)
                {
                    game.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(create.IsEnabled == false && count == 0, "Browsing an existing game never clones or creates it in this UI slice");
                    back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                Find<Button>(dialog, "NewGameFresh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(80));
                Check(create.IsEnabled && name.Text == "My next game", "Choosing Start fresh restores the functional path and preserved name");
                Check(name.IsFocused && name.SelectedText == "My next game", "Naming focuses and selects the preserved name for easy replacement");
                var namingSurface = Find<Border>(dialog, "GameDialogSurface");
                Check(namingSurface.Bounds.Width <= 620 && back.IsEffectivelyVisible && create.IsEffectivelyVisible,
                    "Naming uses a compact view with Back and Create game");
                owner.Width = 600;
                owner.Height = 520;
                Program.Pump(Task.Delay(100));
                var smallName = name.TranslatePoint(default, namingSurface)!.Value;
                var smallCreate = create.TranslatePoint(default, namingSurface)!.Value;
                Check(namingSurface.Bounds.Width <= 552 && smallName.Y >= 0
                    && smallCreate.Y + create.Bounds.Height <= namingSurface.Bounds.Height,
                    "Compact naming keeps the name and actions inside a small window");
                owner.Width = 1840;
                owner.Height = 1000;
                Program.Pump(Task.Delay(100));
                using (var image = new RenderTargetBitmap(new PixelSize((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height)))
                {
                    image.Render(dialog);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "new-game-naming.png"));
                }
                create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => dialog.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text?.Contains("already in use", StringComparison.Ordinal) == true));
                Check(create.IsEnabled && count == 1, "A creation error stays readable and allows retry");
                name.Text = "A different game";
                create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => count == 2);
                Check(create.IsEnabled == false && name.IsEnabled == false && back.IsEnabled == false, "An admitted creation prevents duplicates, navigation and name changes");
                completion.SetResult(true);
                Program.Pump(task);
                Check(created == "A different game" && owner.OwnedWindows.Any() == false, "Successful empty-game creation receives the chosen name and closes the overlay");
                CheckDismissal(owner, app, false);
                CheckDismissal(owner, app, true);
            }
            finally
            {
                foreach (var child in owner.OwnedWindows.ToArray())
                    child.GetType().GetMethod("Complete")!.Invoke(child, null);
                owner.Close();
            }
        }

        private static void CheckDismissal(Window owner, Assembly app, bool outside)
        {
            Func<string, Task> unexpected = _ => throw new InvalidOperationException("Unexpected creation.");

            var task = (Task)app.GetType("GameStudio.App.GameWorkspaceDialogs")!.GetMethod("NewAsync")!
                .Invoke(null, new object[] { owner, unexpected })!;

            Until(() => owner.OwnedWindows.Any());
            var dialog = owner.OwnedWindows.Single();
            Until(() => dialog.GetVisualDescendants().OfType<Button>().Any(item => Id(item) == "NewGameFresh"));
            Find<Button>(dialog, "NewGameFresh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Find<TextBox>(dialog, "NativeNewGameName").Text = "Unused draft";
            Find<Button>(dialog, "NewGameBack").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Program.Pump(Task.Delay(100));

            if (outside)
            {
                var backdrop = (Control)dialog.Content!;
                var pointer = new Avalonia.Input.Pointer(23, Avalonia.Input.PointerType.Mouse, true);
                backdrop.RaiseEvent(new Avalonia.Input.PointerPressedEventArgs(backdrop, pointer, dialog, new Point(1, 1), 0,
                    new Avalonia.Input.PointerPointProperties(Avalonia.Input.RawInputModifiers.LeftMouseButton, Avalonia.Input.PointerUpdateKind.LeftButtonPressed),
                    Avalonia.Input.KeyModifiers.None, 1));
            }
            else
                ((Button)Program.Field(dialog, "_close")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Program.Pump(task, 10);
            Check(owner.OwnedWindows.Any() == false, "Normal starting points close after returning from naming via " + (outside
                ? "backdrop"
                : "X"));
        }

        private static void CheckListScrolling(Window dialog)
        {
            var gameList = Find<ScrollViewer>(dialog, "NewGamePanelContent-1");
            var resourceList = Find<ScrollViewer>(dialog, "NewGamePanelContent-2");
            Check(Math.Abs(gameList.TranslatePoint(default, dialog)!.Value.Y - resourceList.TranslatePoint(default, dialog)!.Value.Y) < 1,
                "Game and resource items start at the same height without search filters");
            foreach (var index in new[] { 1, 2 })
            {
                var panel = Find<Border>(dialog, "NewGameRoute-" + index);
                var list = Find<ScrollViewer>(dialog, "NewGamePanelContent-" + index);
                var rail = Find<ScrollBar>(dialog, "NewGamePanelContent-" + index + "Rail");

                var fixedText = panel.GetVisualDescendants().OfType<TextBlock>()
                    .Where(text => text.Text is "Use an existing game" or "Use a resource"
                        or "Create a separate game based on an existing game."
                        or "Build an HTML game from your proof of concept."
                        or "The original game won't be changed.").ToArray();

                if (index == 1)
                {
                    var note = fixedText.Single(text => text.Text == "The original game won't be changed.");
                    var badge = ((Panel)note.Parent!).Children.OfType<Border>().Single();
                    var status = (TextBlock)badge.Child!;
                    var notePoint = note.TranslatePoint(default, panel)!.Value;
                    var badgeRight = badge.TranslatePoint(new Point(badge.Bounds.Width, 0), panel)!.Value.X;
                    Check(Math.Abs(notePoint.X - badgeRight - 8) <= 1,
                        "Original-game assurance sits just right of the readiness badge");
                    var noteBaseline = (double)note.GetType().GetProperty("RenderedBaseline")!.GetValue(note)!;
                    var statusBaseline = (double)status.GetType().GetProperty("RenderedBaseline")!.GetValue(status)!;
                    Check(Math.Abs(note.TranslatePoint(new Point(0, noteBaseline), panel)!.Value.Y
                        - status.TranslatePoint(new Point(0, statusBaseline), panel)!.Value.Y) <= 1
                        && notePoint.X + note.Bounds.Width <= panel.Bounds.Width,
                        "Inline footer text shares the badge baseline and stays contained");
                }

                var positions = fixedText.Select(text => text.TranslatePoint(default, panel)!.Value).ToArray();
                var filter = panel.GetVisualDescendants().OfType<TextBox>().Single();
                Check(!filter.IsVisible, "Search is hidden in card " + index);
                rail.Value = rail.Maximum;
                Program.Pump(Task.Delay(40));
                Check(list.Offset.Y > 0, "Long item lists scroll inside card " + index);
                Check(fixedText.Select((text, position) => text.TranslatePoint(default, panel)!.Value == positions[position]).All(value => value),
                    "Headings, descriptions and original-game note stay fixed in card " + index);
                foreach (var text in fixedText)
                {
                    var point = text.TranslatePoint(default, panel)!.Value;
                    Check(point.Y >= 0 && point.Y + text.Bounds.Height <= panel.Bounds.Height,
                        "Fixed text remains completely inside card: " + text.Text);
                }
                rail.Value = 0;
            }
            Program.Pump(Task.Delay(40));
        }

        private static void CheckGameImport(Window dialog, Grid creation, Button create, Button back, TextBox name, string? publishedPath)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "direct-import-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Prepare(root);
            var token = CancellationToken.None;

            var bytes = File.ReadAllBytes(publishedPath
                ?? Path.Combine(root, "Data", "Template", "game-template.html"));

            var original = ContainerCodec.Read(Encoding.UTF8.GetString(bytes));

            var published = PublishedGameImport.Inspect("Example.html", bytes, token)
                ?? throw new InvalidOperationException("The published template was treated as a prototype.");

            Check(PublishedGameImport.Inspect("demo.htm", Encoding.UTF8.GetBytes("<html>Prototype</html>"), token) == null,
                "Ordinary HTML follows the prototype route");
            Array.Clear(bytes);

            try
            {
                PublishedGameImport.Inspect("Broken.html", Encoding.UTF8.GetBytes("<script id=\"gamestudio-bundle\">bad</script>"), token);
                throw new InvalidOperationException("Broken exports must never become prototypes.");
            }
            catch (InvalidDataException error)
            {
                Check(error.Message.Contains("damaged"), "Damaged Studio HTML reports a clear error");
            }

            Task? imported = null;

            Func<string, PublishedGameImport, Task> import = (target, game) =>
                imported = game.CreateAsync(Path.Combine(root, "Workspace"), target, token);

            var type = creation.GetType();
            type.GetEvent("ImportGameRequestedEvt")!.AddEventHandler(creation, import);

            try
            {
                type.GetMethod("SelectPublishedGame")!.Invoke(creation, new object[] { published });
                Program.Pump(Task.Delay(100));
                var names = (string[])Program.Field(creation, "_gameNames");

                var suggestion = names.Contains(published.Name, StringComparer.OrdinalIgnoreCase)
                    ? ProjectNamePolicy.SuggestCopyName(published.Name, names)
                    : published.Name;

                Check(name.Text == suggestion && create.IsEnabled
                    && create.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text == "Import game")
                    && dialog.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text?.Contains("Game Studio game recognised") == true),
                    "A recognised game goes straight to import confirmation with a suggested name");
                using (var preview = new RenderTargetBitmap(new PixelSize((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height)))
                {
                    preview.Render(dialog);
                    preview.Save(Path.Combine(AppContext.BaseDirectory, "recognised-game.png"));
                }

                name.Text = "Independent";
                create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(imported!, 60);
                var path = Path.Combine(root, "Workspace", "games", "Independent", "game.html");
                var copy = ContainerCodec.Read(File.ReadAllText(path));
                Check(copy.GameUid != original.GameUid && copy.Resources.Count == original.Resources.Count,
                    "Import creates a fresh identity from the inspected snapshot");

                var opening = (Task)Assembly.Load("GameStudio.App").GetType("GameStudio.App.NativeProjectEngine")!
                    .GetMethod("OpenAsync")!.Invoke(null, new object[] { root, "Independent", token })!;

                Program.Pump(opening, 60);
                var engine = opening.GetType().GetProperty("Result")!.GetValue(opening)!;
                using var owner = (IDisposable)engine;

                try
                {
                    Check(engine.GetType().GetProperty("IsCreating")!.GetValue(engine) is false
                        && engine.GetType().GetProperty("Creation")!.GetValue(engine) == null,
                        "The imported game opens with Request changes and no prototype");
                }
                finally
                {
                    Program.Pump((Task)engine.GetType().GetMethod("CloseAsync")!.Invoke(engine, null)!, 60);
                }
                back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                name.Text = "";
            }
            finally
            {
                type.GetEvent("ImportGameRequestedEvt")!.RemoveEventHandler(creation, import);
                FixtureFolders.Delete(root);
            }
        }

        private static ResourceBundleDto CreateResource()
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "new-game-resource-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(directory);
            var library = new ResourceLibraryStore(directory);
            var id = "resource-" + Guid.NewGuid().ToString("N");
            var staging = library.CreateStagingAsync(id, System.Threading.CancellationToken.None);
            Program.Pump(staging);
            File.WriteAllText(library.StagedFile(id, "prototype.html"), "<!doctype html><title>Prototype fixture</title>");

            var complete = library.CompleteAsync(id, ResourceResponse.Parse("NAME: Orbit racer\nDESCRIPTION: An HTML prototype\nPAYLOAD: INLINE\nFILENAME: prototype.html\nCONTENT:\n<!doctype html>"),
                "Fixture", System.Threading.CancellationToken.None);

            Program.Pump(complete);

            var scene = new Border { Width = 128, Height = 72, Background = Brushes.CadetBlue,
                Child = new TextBlock { Text = "HTML\nPROTOTYPE", Foreground = Brushes.White, FontSize = 14,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };

            scene.Measure(new Size(128, 72));
            scene.Arrange(new Rect(0, 0, 128, 72));
            using var image = new RenderTargetBitmap(new PixelSize(128, 72));
            image.Render(scene);
            using var stream = new MemoryStream();
            image.Save(stream);
            var bytes = stream.ToArray();
            Program.Pump(new ResourcePreviewStore(complete.Result).SaveAsync(bytes, bytes));
            var saved = library.SaveAsync(complete.Result, "Orbit racer", null, System.Threading.CancellationToken.None);
            Program.Pump(saved);

            return saved.Result;
        }

        // Exercise the real catalogue adapter without depending on the developer's games or snaps.
        private static Array SampleGames(Assembly app)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "new-game-list-" + Guid.NewGuid().ToString("N"));

            try
            {
                FixtureFolders.Prepare(root);
                var template = Path.Combine(root, "Data", "Template", "game-template.html");
                var folder = Directory.CreateDirectory(Path.Combine(root, "Workspace", "games", "Sample"));
                File.Copy(template, Path.Combine(folder.FullName, "game.html"));
                var adapter = app.GetType("GameStudio.App.NativeWorkspaceAdapter", true)!;
                var entries = (Array)adapter.GetMethod("Describe")!.Invoke(null, new object[] { root })!;
                var game = entries.Cast<object>().Single();
                var samples = Array.CreateInstance(game.GetType(), 12);
                for (var index = 0; index < samples.Length; index++)
                    samples.SetValue(game, index);

                return samples;
            }
            finally
            {
                FixtureFolders.Delete(root);
            }
        }

        private static void SaveIconPreview(Assembly app)
        {
            var icons = app.GetType("GameStudio.App.StudioIcons")!;
            var data = (string)icons.GetField("HtmlFile")!.GetValue(null)!;
            var items = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 32, VerticalAlignment = VerticalAlignment.Center };
            foreach (var size in new[] { 22.0, 48.0, 96.0 })
            {
                var item = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
                item.Children.Add((Control)icons.GetMethod("Create")!.Invoke(null, new object[] { data, Brushes.LightSteelBlue, size })!);
                item.Children.Add(new TextBlock { Text = size + " px", Foreground = Brushes.LightSteelBlue, HorizontalAlignment = HorizontalAlignment.Center });
                items.Children.Add(item);
            }
            var surface = new Border { Width = 360, Height = 190, Padding = new Thickness(28), Background = new SolidColorBrush(Color.Parse("#101E30")), Child = items };
            surface.Measure(new Size(360, 190));
            surface.Arrange(new Rect(0, 0, 360, 190));
            using var render = new RenderTargetBitmap(new PixelSize(360, 190));
            render.Render(surface);
            render.Save(Path.Combine(AppContext.BaseDirectory, "html-file-icon-sizes.png"));
        }

        private static string? Id(Control control)
            => AutomationProperties.GetAutomationId(control);

        private static T Find<T>(Window owner, string id) where T : Control
            => owner.GetVisualDescendants().OfType<T>().Single(item => Id(item) == id);

        private static void Until(Func<bool> condition)
        {
            var until = DateTime.UtcNow.AddSeconds(15);
            while (condition() == false && DateTime.UtcNow < until)
                Program.Pump(Task.Delay(30));
            Check(condition(), "Owned New game view reached the expected state");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
