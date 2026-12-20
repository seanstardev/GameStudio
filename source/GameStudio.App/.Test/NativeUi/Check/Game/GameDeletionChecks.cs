using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class GameDeletionChecks
    {
        internal static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "delete-game-ui-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));
            var template = File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"));
            foreach (var name in new[] { "Alpha (2)", "Beta" })
                Program.Pump(workspace.CreateAsync(name, template));
            var alphaFolder = Path.Combine(root, "Workspace", "games", "Alpha (2)");
            var alphaStore = new CheckpointStore(alphaFolder);
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jN1sAAAAASUVORK5CYII=");
            alphaStore.Create("alpha", "First checkpoint", png, alphaStore.CaptureIdentity());
            var records = TestUserPlanner.Create(new FileProjectStorage(alphaFolder));
            Program.Pump(records.WriteAsync("user", "slot-1", "{\"level\":2}", null));
            alphaStore.Create("beta", "Second checkpoint", png, alphaStore.CaptureIdentity());
            Directory.CreateDirectory(Path.Combine(root, "Workspace", "resource"));
            File.WriteAllText(Path.Combine(root, "Workspace", "resource", "global.fixture"), "shared resource stays");
            Directory.CreateDirectory(Path.Combine(root, "Workspace", "browser-data"));
            File.WriteAllText(Path.Combine(root, "Workspace", "browser-data", "signins.fixture"), "shared sign-ins stay");
            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            Call(settings, "EnsureCreated");
            Call(settings, "SaveOpenGames", root, new[] { "Alpha (2)", "Beta" }, "Alpha (2)");
            Call(settings, "SavePublishFolder", root, "Alpha (2)", Path.Combine(root, "published-alpha"));
            Call(settings, "SavePublishFolder", root, "Beta", Path.Combine(root, "published-beta"));
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));
            var agent = Program.Create("AgentDefinitionDto", "fixture", "Offline", "favicon", "https://fixture.invalid/", "Private fixture", false, "", Array.Empty<string>());
            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            Call(catalog, "Save", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()));
            var window = (Window)Program.Create("MainWindowView");
            Program.Set(window, "_settings", settings);
            Program.Set(window, "_agentCatalog", catalog);
            window.Position = new PixelPoint(-3000, 40);
            window.ShowActivated = false;

            try
            {
                window.Show();
                Program.Pump((Task)Program.Field(window, "_startupTask"), 90);
                Until(() => ((IList)Program.Field(window, "_projects")).Count == 2);
                var alpha = Program.Field(window, "_activeProject");
                var beta = ((IList)Program.Field(window, "_projects")).Cast<object>().Single(project => (string)Property(project, "Name") == "Beta");
                var betaBrowser = Property(beta, "Browser");
                var betaGame = File.ReadAllBytes(Path.Combine(root, "Workspace", "games", "Beta", "game.html"));
                Check(window.GetVisualDescendants().OfType<Button>().All(button => AutomationProperties.GetAutomationId(button) != "NativeDeleteGame"),
                    "Delete game is absent from the main toolbar");

                var toolbarControls = new Control[]
                {
                    (ComboBox)Program.Field(window, "_theme"),
                    Find<Button>(window, "NativeNewGame"),
                    Find<Button>(window, "NativeOpenGame")
                };

                Check(toolbarControls.All(control => control.Width == 130 && Math.Abs(control.Bounds.Width - 130) < 0.1),
                    "Theme, New game and Open game have identical explicit and rendered widths");

                Call(Property(alpha, "Activities"), "Begin", "diff-delete-busy", "Fixture", "Alpha (2)", "Pending fixture activity");
                Check(((string?)Call(window, "DeleteBlockReason", alpha))?.Contains("activities") == true,
                    "Running or pending work retains its deletion refusal");
                Call(Property(alpha, "Activities"), "Reset");
                alpha.GetType().GetProperty("HistoryBusy")!.SetValue(alpha, true);
                var settingsView = Settings();
                var delete = Find<Button>(settingsView, "NativeDeleteGame");
                Check(delete.IsEnabled == false && (ToolTip.GetTip(delete)?.ToString()
                    ?? "").Contains("checkpoint"), "Settings disables Delete game with a useful busy explanation");
                Save(settingsView, "settings-delete-disabled.png");
                Check(ComposedAlignmentChecks.Audit(settingsView, "Game settings") == 0, "Settings icon and caption alignment");

                var sections = settingsView.GetVisualDescendants().OfType<TextBlock>()
                    .Where(item => item.Text is "Alpha (2)" or "User saves" or "Rename game").ToArray();

                Check(sections.Length == 3 && sections.All(item =>
                {
                    var icon = ((Panel)item.GetVisualParent()!).Children.OfType<Viewbox>().Single();
                    var centre = icon.TranslatePoint(new Point(0, icon.Bounds.Height / 2), settingsView)!.Value.Y;
                    var caption = (double)item.GetType().GetProperty("AlignmentCentre")!.GetValue(item)!;

                    return Math.Abs(centre - item.TranslatePoint(new Point(0, caption), settingsView)!.Value.Y) <= 0.5;
                }), "All three settings section icons centre on their headings");
                Check(settingsView.GetVisualDescendants().OfType<Button>().All(button =>
                    AutomationProperties.GetAutomationId(button) != "GameSettingsCancel"), "Game settings omits the footer Back button");
                var renameField = Find<TextBox>(settingsView, "NativeRenameGameName");
                var originalName = renameField.Text;
                renameField.Text = "Unsaved rename";
                SettingsClose(settingsView).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(settingsView.IsVisible && renameField.Text == "Unsaved rename", "Close protects unsaved renames");
                renameField.Text = originalName;
                SettingsClose(settingsView).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => (bool)Program.Field(window, "_nativeGameDialogOpen") == false);
                alpha.GetType().GetProperty("HistoryBusy")!.SetValue(alpha, false);
                Program.Pump(records.WriteAsync("user", "slot-2", "{\"level\":3,\"coins\":42,\"items\":[\"key\",\"torch\"]}", null));
                var original = File.ReadAllBytes(Path.Combine(alphaFolder, "game.html"));
                var saveSettings = Settings();
                Find<Button>(saveSettings, "ManageUserSaves").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => saveSettings.OwnedWindows.Any(item => item.Title == "User saves"));
                var saves = saveSettings.OwnedWindows.Single(item => item.Title == "User saves");
                Save(saves, "user-saves.png");
                Check(ComposedAlignmentChecks.Audit(saves, "User saves") == 0, "User saves icon and caption alignment");
                Check(saves.GetVisualDescendants().OfType<SelectableTextBlock>()
                    .Select(item => string.Concat(item.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text)))
                    .Any(text => text.Contains("coins") && text.Contains("revision") == false),
                    "User saves shows the latest payload without its storage envelope");
                Window ConfirmReset()
                {
                    Find<Button>(saves, "ResetUserSaves").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Until(() => saves.OwnedWindows.Any(item => item.Title == "Reset progress?"));

                    return saves.OwnedWindows.Single(item => item.Title == "Reset progress?");
                }

                var confirm = ConfirmReset();
                Save(confirm, "reset-progress.png");
                Find<Button>(confirm, "BackToUserSaves").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => Find<Button>(saves, "ResetUserSaves").IsEffectivelyEnabled);
                Check(records.ListAsync("user").Result.Count == 2, "Backing out keeps both saves");
                confirm = ConfirmReset();
                var revision = records.ReadAsync("user", "slot-2").Result!.Revision;
                Program.Pump(records.WriteAsync("user", "slot-2", "{\"coins\":43}", revision));
                Find<Button>(confirm, "ResetUserSaves").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => Find<Button>(saves, "ResetUserSaves").IsEffectivelyEnabled);
                Check(records.ListAsync("user").Result.Count == 2 && saves.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text?.Contains("Saves changed") == true),
                    "Changed saves require a fresh review");
                confirm = ConfirmReset();
                Find<Button>(confirm, "ResetUserSaves").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => saves.IsVisible == false || Find<Button>(saves, "ResetUserSaves").IsEffectivelyEnabled);
                Check(saves.IsVisible == false && Directory.GetFiles(Path.Combine(alphaFolder, "user"), "*.json*").Length == 0
                    && original.SequenceEqual(File.ReadAllBytes(Path.Combine(alphaFolder, "game.html"))), "Reset removes live saves and backups while keeping the game");
                Until(() => saveSettings.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text == "No saved progress"));
                SettingsClose(saveSettings).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => (bool)Program.Field(window, "_nativeGameDialogOpen") == false);
                var history = (Control)Property(alpha, "HistoryPane");
                ((Button)Program.Field(history, "_saves")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => window.OwnedWindows.Any(item => item.Title == "User saves"));
                saves = window.OwnedWindows.Single(item => item.Title == "User saves");
                Save(saves, "empty-saves.png");
                Check(saves.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text == "No saved progress")
                    && Find<Button>(saves, "ResetUserSaves").IsEffectivelyVisible == false, "History opens the empty viewer without destructive controls");
                saves.Close();
                Program.Pump(records.WriteAsync("user", "slot-1", "{\"level\":2}", null));
                OpenDelete();
                var dialog = Dialog();
                var heading = dialog.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Delete game?");
                var headingIcon = ((Panel)heading.GetVisualParent()!).Children.OfType<Viewbox>().Single();
                ComposedAlignmentChecks.CheckOverlayTitle(dialog, headingIcon, heading);
                var iconCenter = headingIcon.TranslatePoint(new Point(0, headingIcon.Bounds.Height / 2), dialog)!.Value.Y;
                var textCenter = heading.TranslatePoint(new Point(0, (double)heading.GetType().GetProperty("AlignmentCentre")!.GetValue(heading)!), dialog)!.Value.Y;
                Check(Math.Abs(iconCenter - textCenter) < 0.5
                    && headingIcon.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>()
                        .Any(path => Equals(path.Stroke, Avalonia.Media.Brushes.IndianRed)),
                    "Delete heading icon is red and vertically centered beside the title");

                Check(dialog.GetVisualDescendants().OfType<TextBlock>().All(label =>
                    label.Text?.Contains("restore", StringComparison.OrdinalIgnoreCase) != true),
                    "Delete game does not suggest recovering a deleted folder");

                var no = Find<Button>(dialog, "DeleteGameNo");
                Check(no.IsDefault && no.IsCancel, "No is the default and Escape-safe deletion action");
                var actions = (Grid)no.GetVisualParent()!;
                Check(actions.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Right
                    && actions.ColumnDefinitions.All(column => column.Width.IsAuto),
                    "Delete game actions use compact bottom-right alignment rather than stretching across the form");
                Check(dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => (text.Text
                    ?? "").Contains("2 checkpoints")),
                    "Confirmation includes the actual checkpoint count");
                Check(dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text?.Contains("2 checkpoints and saved progress.", StringComparison.Ordinal) == true)
                    && dialog.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text?.Contains("local resources", StringComparison.Ordinal) != true),
                    "Deletion summary includes actual checkpoints and saved progress without inventing local resources");
                Save(dialog, "delete-game-confirmation.png");
                no.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CloseSettings();
                Until(() => dialog.IsVisible == false && (bool)Program.Field(window, "_nativeGameDialogOpen") == false);
                Check(Directory.Exists(alphaFolder) && ((IList)Program.Field(window, "_projects")).Count == 2,
                    "No leaves the project folder and both open games intact");
                OpenDelete();
                dialog = Dialog();
                alpha.GetType().GetProperty("HistoryBusy")!.SetValue(alpha, true);
                Find<Button>(dialog, "DeleteGameYes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => Find<Button>(dialog, "DeleteGameYes").IsEnabled == false && Find<Button>(dialog, "DeleteGameNo").IsEnabled);
                Check(Directory.Exists(alphaFolder) && (bool)Property(alpha, "Closing") == false,
                    "A save/checkpoint operation starting after confirmation opens refuses deletion before closing the game");
                Check(Find<Button>(dialog, "DeleteGamePermanent").IsVisible == false,
                    "Late busy work never offers a permanent-deletion bypass");
                Find<Button>(dialog, "DeleteGameNo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CloseSettings();
                Until(() => dialog.IsVisible == false && (bool)Program.Field(window, "_nativeGameDialogOpen") == false);
                alpha.GetType().GetProperty("HistoryBusy")!.SetValue(alpha, false);
                Call(Property(beta, "Activities"), "Begin", "diff-keep", "Fixture", "Beta", "Other game work stays running");
                Call(window, "UpdatePostControls");
                Check(Call(window, "DeleteBlockReason", alpha) == null,
                    "Another game's activity does not block deletion of the selected idle game");
                OpenDelete();
                dialog = Dialog();
                Find<Button>(dialog, "DeleteGameYes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(Find<StackPanel>(dialog, "DeleteGameProgress").IsVisible, "Acceptance reveals spinner, phase text and progress bar before file work");
                Until(() => dialog.IsVisible == false && Directory.Exists(alphaFolder) == false);
                Program.Pump((Task)Program.Field(window, "_deleteCompletion"), 60);
                Check(ReferenceEquals(Program.Field(window, "_activeProject"), beta) && ReferenceEquals(Property(beta, "Browser"), betaBrowser)
                    && (bool)Program.Field(betaBrowser, "_engineClosing") == false,
                    "Successful deletion activates the retained second game without recreating or closing its browser");
                Check((int)Property(Property(beta, "Activities"), "ActiveCount") == 1
                    && betaGame.SequenceEqual(File.ReadAllBytes(Path.Combine(root, "Workspace", "games", "Beta", "game.html")))
                    && File.ReadAllText(Path.Combine(root, "Workspace", "resource", "global.fixture")) == "shared resource stays"
                    && File.ReadAllText(Path.Combine(root, "Workspace", "browser-data", "signins.fixture")) == "shared sign-ins stay",
                    "Other activity, game content, shared resources and sign-in fixtures survive deletion");
                Check(((IDictionary)Program.Field(window, "_promptLibraries")).Contains(Path.Combine(alphaFolder, "game.html")) == false,
                    "Reusing a deleted game's name cannot resurrect its retained prompt library");
                Program.Pump((Task)Program.Field(window, "_settingsWriteTask"), 30);
                var remembered = (System.Collections.Generic.IReadOnlyList<string>)Call(settings, "LoadOpenGames", root)!;
                Check(remembered.SequenceEqual(new[] { "Beta" }) && Call(settings, "LoadPublishFolder", root, "Alpha (2)") == null
                    && (string?)Call(settings, "LoadPublishFolder", root, "Beta") == Path.Combine(root, "published-beta"),
                    "Restart metadata and publishing preferences forget only the recycled game");
                Call(Property(beta, "Activities"), "Reset");
                Call(window, "UpdatePostControls");
                OpenDelete();
                dialog = Dialog();
                Check(dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text?.StartsWith("The whole game folder will move.", StringComparison.Ordinal) == true),
                    "A game with no extra saved content omits the including list and zero-checkpoint wording");
                Find<Button>(dialog, "DeleteGameYes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => dialog.IsVisible == false && (bool)Program.Field(window, "_nativeGameDialogOpen") == false);
                Program.Pump((Task)Program.Field(window, "_deleteCompletion"), 60);
                var remaining = Program.Field(window, "_activeProject");
                Check(remaining == null && ((IList)Program.Field(window, "_projects")).Count == 0
                    && ((Control)Program.Field(window, "_landing")).IsVisible && Call(window, "DeleteBlockReason", remaining) != null
                    && Directory.Exists(Path.Combine(root, "Workspace", "games", ".none")) == false,
                    "Deleting the last game shows the normal empty workspace without creating a phantom project and disables Delete game");
                Console.WriteLine("PASS Full native game deletion flow and multi-game preservation.");

                Window Settings()
                {
                    var active = Program.Field(window, "_activeProject");
                    _ = Call(window, "HandleNativeGameActionAsync", "settings", (string)Property(active, "Id"));
                    Until(() => window.OwnedWindows.Any(item => item.Title == "Game settings"));

                    return window.OwnedWindows.Single(item => item.Title == "Game settings");
                }

                void OpenDelete()
                {
                    var settingsView = Settings();
                    var action = Find<Button>(settingsView, "NativeDeleteGame");
                    Check(action.IsEnabled, "Idle game settings offers Delete game");
                    Save(settingsView, "game-settings-delete.png");
                    action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Until(() => window.OwnedWindows.Any(item => item.Title == "Delete game?"));
                }

                static Button SettingsClose(Window settings)
                    => settings.GetVisualDescendants().OfType<Button>().Single(button =>
                        AutomationProperties.GetName(button) == "Close Game settings");

                void CloseSettings()
                {
                    Until(() => window.OwnedWindows.All(item => item.Title != "Delete game?"));
                    var settingsView = window.OwnedWindows.Single(item => item.Title == "Game settings");

                    var closeSettings = SettingsClose(settingsView);

                    Until(() => Find<Button>(settingsView, "NativeDeleteGame").IsEffectivelyEnabled);
                    Check(settingsView.IsVisible, "Back from deletion returns to the retained Game settings view");
                    closeSettings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }

                Window Dialog()
                {
                    Until(() => window.OwnedWindows.Any(item => item.Title == "Delete game?"));
                    var result = window.OwnedWindows.Single(item => item.Title == "Delete game?");
                    Until(() => result.GetVisualDescendants().OfType<Button>().Any(item => AutomationProperties.GetAutomationId(item) == "DeleteGameYes"));

                    return result;
                }
            }
            finally
            {
                foreach (var project in ((IList)Program.Field(window, "_projects")).Cast<object>())
                    Call(Property(project, "Activities"), "Reset");
                foreach (var owned in window.OwnedWindows.ToArray())
                    owned.GetType().GetMethod("Complete")?.Invoke(owned, null);
                window.Close();
                Until(() => window.IsVisible == false);
            }
        }

        private static object Property(object item, string name)

            => item.GetType().GetProperty(name)!.GetValue(item)!;
        private static object? Call(object item, string name, params object?[] args)
            => item.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(item, args);
        private static T Find<T>(Window window, string id) where T : Control
            => window.GetVisualDescendants().OfType<T>().Single(item => AutomationProperties.GetAutomationId(item) == id);

        private static void Save(Window window, string name)
        {
            Program.Pump(Task.Delay(100));
            using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
            image.Render(window);
            image.Save(Path.Combine(AppContext.BaseDirectory, name));
        }

        private static void Until(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(90);
            while (ready() == false)
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException("Game deletion UI did not settle.");
                Program.Pump(Task.Delay(20));
            }
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
