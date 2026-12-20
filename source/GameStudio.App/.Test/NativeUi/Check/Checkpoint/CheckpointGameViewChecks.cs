using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class CheckpointGameViewChecks
    {
        internal static void Exercise(Window dialog, Task<string?> operation, string folder, string gameName, CheckpointInfoDto entry)
        {
            var sourceGame = File.ReadAllBytes(Path.Combine(folder, "game.html"));
            var store = new CheckpointStore(folder);
            var checkpointBytes = Snapshot(Path.Combine(folder, "checkpoint"));
            var projects = Path.GetDirectoryName(folder)!;
            Directory.CreateDirectory(Path.Combine(projects, entry.GameName + " (2)"));
            Check(dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Checkpoint #" + entry.Number)
                && AutomationProperties.GetName(Find<Button>(dialog, "Checkpoint-" + entry.Number))?.StartsWith("Checkpoint #" + entry.Number, StringComparison.Ordinal) == true,
                "Checkpoint headings and accessible card labels consistently include the number sign");
            var create = Find<Button>(dialog, "NewGameFromCheckpoint");
            Check(create.IsVisible && create.Bounds.Width > 150, "Checkpoint footer includes a usable third New game from checkpoint action");
            Save(dialog, "checkpoint-new-game-footer.png");

            var owner = dialog.Owner as Window
                ?? dialog;

            Find<Button>(dialog, "RestoreCheckpoint").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => owner.OwnedWindows.Any(window => window.Title == "Restore checkpoint?"));
            var restore = owner.OwnedWindows.Single(window => window.Title == "Restore checkpoint?");
            Until(() => restore.GetVisualDescendants().OfType<TextBlock>().Any(text => AutomationProperties.GetAutomationId(text) == "CheckpointRestoreQuestion"));
            var question = Find<TextBlock>(restore, "CheckpointRestoreQuestion");
            Check(string.Concat(question.Inlines!.OfType<Run>().Select(run => run.Text)) == "Restore checkpoint #" + entry.Number + " for " + entry.GameName + "?"
                && question.Inlines!.OfType<Run>().Single(run => run.Text == entry.GameName).FontWeight == FontWeight.Bold,
                "Restore question renders the exact name in bold without wrapping it in brackets");
            Save(restore, "checkpoint-new-game-restore-question.png");
            Find<Button>(restore, "CheckpointRestoreNo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => restore.IsVisible == false);
            create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => dialog.OwnedWindows.Any(window => window.Title == "New game from checkpoint"));
            var naming = dialog.OwnedWindows.Single(window => window.Title == "New game from checkpoint");
            Until(() => naming.GetVisualDescendants().OfType<TextBox>().Any(text => AutomationProperties.GetAutomationId(text) == "NativeNewGameName"));
            var input = Find<TextBox>(naming, "NativeNewGameName");
            var submit = Find<Button>(naming, "NativeNewGameCreate");
            Check(input.Text == entry.GameName + " (3)", "Naming suggests the next available number and permits edits");
            Save(naming, "checkpoint-new-game-naming.png");
            input.Text = "../unsafe";
            submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => input.IsEnabled);
            Check(naming.IsVisible && input.Text == "../unsafe", "Invalid names keep the form and draft available for correction");
            input.Text = entry.GameName + " (3)";
            submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Find<StackPanel>(naming, "NewGameProgress").IsVisible,
                "Creation immediately shows the existing spinner, progress bar and phase before copy work");
            Until(() => dialog.IsVisible == false);
            Program.Pump(operation);
            var created = operation.Result;
            Check(created == entry.GameName + " (3)", "The overlay returns the new game name for normal opening after success");
            var target = Path.Combine(projects, created!);
            CheckFork(target, store.ReadGame(entry.Folder));
            Check(sourceGame.SequenceEqual(File.ReadAllBytes(Path.Combine(folder, "game.html")))
                && checkpointBytes.SequenceEqual(Snapshot(Path.Combine(folder, "checkpoint"))),
                "Creating a separate game leaves the original game and every checkpoint unchanged");
            Console.WriteLine("PASS Focused checkpoint new-game UI flow for " + gameName);
        }

        private static T Find<T>(Window window, string id) where T : Control
            => window.GetVisualDescendants().OfType<T>().Single(item => AutomationProperties.GetAutomationId(item) == id);

        private static string[] Snapshot(string folder)
            => Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => path + ":" + ContentIdentity.Hash(File.ReadAllBytes(path)) + ":" + File.GetLastWriteTimeUtc(path).Ticks).ToArray();

        internal static void CheckFork(string folder, byte[] checkpoint)
        {
            var bytes = File.ReadAllBytes(Path.Combine(folder, "game.html"));
            var original = ContainerCodec.Read(Encoding.UTF8.GetString(checkpoint));
            var copy = ContainerCodec.Read(Encoding.UTF8.GetString(bytes));
            Check(copy.GameUid != original.GameUid, "The new game has its own identity");

            // Rebuild from the checkpoint with only the new identity, including the generated manifest.
            var catalog = JsonNode.Parse(original.CatalogJson)!.AsObject();
            catalog["gameUid"] = copy.GameUid;
            var expected = ContainerCodec.Write(ContainerCodec.ReadCatalog(catalog.ToJsonString()));
            Check(bytes.SequenceEqual(Encoding.UTF8.GetBytes(expected)),
                "The complete new game matches the selected checkpoint rebuilt with its new identity");
            Check(GameArchive.Expand(File.ReadAllBytes(Path.Combine(folder, "state", "base.html"))).SequenceEqual(bytes),
                "The new history baseline matches the published game byte for byte");
        }

        private static void Save(Window window, string name)
        {
            Program.Pump(Task.Delay(100));
            using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
            image.Render(window);
            image.Save(Path.Combine(AppContext.BaseDirectory, name));
        }

        private static void Until(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(60);
            while (ready() == false)
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException("Checkpoint new-game UI did not settle.");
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
