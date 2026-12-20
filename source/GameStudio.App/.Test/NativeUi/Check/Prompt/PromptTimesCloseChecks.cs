using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class PromptTimesCloseChecks
    {
        public static void Run()
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "prompt-times-close-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            VerifyPrompts(folder);
            VerifyDraft(folder);
            VerifyTypes(folder);
            ScrollSpacingChecks.Run();
            VerifyClose(folder);
            Console.WriteLine("PASS Timestamped prompt menus, Clear prompts and all-game close confirmation.");
        }

        private static void VerifyDraft(string folder)
        {
            var game = Path.Combine(folder, "game.html");
            const string message = "  First <line> &\nsecond line  ";
            var id = new string('a', 64);

            object Open(TextBox input)
            {
                var library = Program.Create("PromptLibraryModel");
                Call(library, "SetGamePath", game);
                var view = Program.Create("PromptHistoryView", input, library);
                Program.Pump((Task)Call(view, "InitializeAsync")!);

                return view;
            }

            var input = new TextBox();
            var history = Open(input);
            input.Text = message;
            var draft = Call(history, "get_Draft")!;
            Call(draft, "Add", Program.Create("PromptAttachmentDto", "Game", "", "Game", ""));
            Call(draft, "Add", Program.Create("PromptAttachmentDto", "Snap", id, "Snap 1", ""));
            Call(draft, "Add", Program.Create("PromptAttachmentDto", "Resource", "island", "Island", "Global"));
            Program.Pump((Task)Call(history, "SaveUnfinishedAsync")!);
            Call(history, "Reset");
            input = new TextBox();
            history = Open(input);
            Check(input.Text == message, "Exact unfinished text survives a fresh session");
            var library = Program.Field(history, "_library");
            Check(((string[])Call(library, "StoredSnapIds")!).Contains(id), "Draft protects its snap from collection");
            draft = Call(history, "get_Draft")!;
            var items = ((System.Collections.IEnumerable)Call(draft, "get_Items")!).Cast<object>().ToArray();
            Check(items.Select(item => (string)Call(item, "get_Kind")!).SequenceEqual(new[] { "Game", "Snap", "Resource" })
                && (string)Call(items[2], "get_Scope")! == "Global", "Ordered attachments retain resource scope");
            input.Text = "";
            Program.Pump((Task)Call(history, "SaveUnfinishedAsync")!);
            Call(history, "Reset");
            history = Open(new TextBox());
            draft = Call(history, "get_Draft")!;
            Check(((System.Collections.IEnumerable)Call(draft, "get_Items")!).Cast<object>().Count() == 3, "Attachment-only draft survives");
            Call(draft, "Clear");
            Program.Pump((Task)Call(history, "SaveUnfinishedAsync")!);
            Call(history, "Reset");
            history = Open(new TextBox());
            Check(Call(Program.Field(history, "_library"), "get_Unfinished") == null, "Cleared draft stays cleared");
            Call(history, "Reset");
        }

        private static void VerifyPrompts(string folder)
        {
            File.WriteAllText(Path.Combine(folder, "game.html"), "private game");
            Directory.CreateDirectory(Path.Combine(folder, "studio"));
            File.WriteAllText(Path.Combine(folder, "studio", "prompts.xml"), "<Prompts version='1'><Recent><Prompt>Legacy recent</Prompt></Recent><Saved><Prompt>Legacy saved</Prompt></Saved></Prompts>");
            var model = Program.Create("PromptLibraryModel");
            Call(model, "SetGamePath", Path.Combine(folder, "game.html"));
            var input = new TextBox();
            var history = (Control)Program.Create("PromptHistoryView", input, model);
            Program.Pump((Task)Call(history, "InitializeAsync")!);
            var mode = model.GetType().Assembly.GetType("GameStudio.App.PromptRequestModeEnum")!;
            Call(history, "SetRequestType", Enum.Parse(mode, "Resource"));
            Call(history, "RecordPost", "Posted prompt\nSecond line");
            Program.Pump((Task)history.GetType().GetProperty("Completion")!.GetValue(history)!);
            var popup = (Popup)Program.Field(Program.Field(history, "_open"), "_popup");
            var menu = popup.Child!;
            popup.Child = null;
            var window = new Window { Width = 440, Height = 340, Content = menu, Position = new PixelPoint(-3000, 40), ShowActivated = false };
            window.Show();

            try
            {
                Program.Pump(Task.Delay(100));
                var rows = ((StackPanel)Program.Field(history, "_items")).Children.OfType<Grid>().ToArray();
                Check(rows.Length == 2 && rows.All(row => Math.Abs(row.Bounds.Height - 60) < 1), "Uniform compact 60px prompt rows");
                var firstText = (StackPanel)rows[0].Children.OfType<Button>().Single().Content!;
                var newestText = (StackPanel)rows[1].Children.OfType<Button>().Single().Content!;
                Check(firstText.GetVisualDescendants().OfType<TextBlock>().First().Text == "Date unknown", "Legacy timestamp displays unknown");
                Check(newestText.GetVisualDescendants().OfType<TextBlock>().First().Text!.Contains("just now", StringComparison.Ordinal), "New timestamp and relative hint are visible");
                Check(firstText.GetVisualDescendants().OfType<Control>().Any(control => AutomationProperties.GetAutomationId(control) == "PromptType-PromptOnly"), "Legacy prompt displays the generic speech bubble");
                Check(newestText.GetVisualDescendants().OfType<Control>().Any(control => AutomationProperties.GetAutomationId(control) == "PromptType-Resource"), "Recent prompt displays its recorded Resource icon beside the date");
                var clear = (Button)Program.Field(history, "_clearRecent");
                var scroll = (ScrollViewer)Program.Field(history, "_scroll");
                Check(Math.Abs(clear.Bounds.Right - scroll.Bounds.Right) < 2 && clear.Bounds.Top >= scroll.Bounds.Bottom, "Clear prompts is below the newest item at bottom right");
                Call(history, "SetRequestType", Enum.Parse(mode, "Project"));
                var actions = rows[1].Children.OfType<StackPanel>().Single();
                ((Button)actions.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump((Task)history.GetType().GetProperty("Completion")!.GetValue(history)!);
                Check(File.ReadAllText(Path.Combine(folder, "studio", "prompts.xml")).Contains("sentAtUtc=", StringComparison.Ordinal), "Saved from Recent keeps timestamp metadata");
                var reload = Program.Create("PromptLibraryModel");
                Call(reload, "SetGamePath", Path.Combine(folder, "game.html"));
                Program.Pump((Task)Call(reload, "LoadAsync")!);
                var loaded = ((IEnumerable)reload.GetType().GetProperty("SavedEntries")!.GetValue(reload)!).Cast<object>().Last();
                Check(loaded.GetType().GetProperty("RequestType")!.GetValue(loaded)!.ToString() == "Resource", "Saving a Recent prompt preserves its type across sessions");
                using (var image = new RenderTargetBitmap(new PixelSize((int)menu.Bounds.Width, (int)menu.Bounds.Height)))
                {
                    image.Render(menu);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "prompt-timestamps.png"));
                }

                clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump((Task)history.GetType().GetProperty("Completion")!.GetValue(history)!);
                Check(((ICollection)model.GetType().GetProperty("Recent")!.GetValue(model)!).Count == 0, "Footer clears Recent");
                Check(((ICollection)model.GetType().GetProperty("Saved")!.GetValue(model)!).Count == 2 && clear.IsEnabled == false, "Footer preserves Saved and disables when empty");
                Call(history, "Reset");
            }
            finally
            {
                window.Close();
            }
        }

        private static void VerifyTypes(string folder)
        {
            var typed = Path.Combine(folder, "typed");
            Directory.CreateDirectory(typed);
            var game = Path.Combine(typed, "game.html");
            var file = Path.Combine(typed, "studio", "prompts.xml");
            File.WriteAllText(game, "unchanged game");
            var model = Program.Create("PromptLibraryModel");
            Call(model, "SetGamePath", game);
            Program.Pump((Task)Call(model, "LoadAsync")!);
            var type = model.GetType().Assembly.GetType("GameStudio.App.PromptRequestModeEnum")!;
            foreach (var name in new[] { "Project", "PromptOnly", "Resource", "Plan" })
            {
                var mode = Enum.Parse(type, name);
                Call(model, "RecordTypedAt", name, DateTimeOffset.UtcNow, mode);
                Program.Pump((Task)Call(model, "SaveTypedAsync", name, mode, false)!);
            }
            Program.Pump((Task)Call(model, "SaveRecentAsync")!);
            Program.Pump((Task)Call(model, "LoadAsync")!);
            foreach (var section in new[] { "RecentEntries", "SavedEntries" })
            {
                var entries = ((IEnumerable)model.GetType().GetProperty(section)!.GetValue(model)!).Cast<object>().ToArray();
                Check(entries.Length == 4 && entries.All(entry => entry.GetType().GetProperty("Text")!.GetValue(entry)!.ToString()
                    == entry.GetType().GetProperty("RequestType")!.GetValue(entry)!.ToString()), "All four request types round trip through " + section);
            }
            Program.Pump((Task)Call(model, "SaveTypedAsync", "Unsent plan", Enum.Parse(type, "Plan"), false)!);
            Program.Pump((Task)Call(model, "LoadAsync")!);
            var draft = ((IEnumerable)model.GetType().GetProperty("SavedEntries")!.GetValue(model)!).Cast<object>().Last();
            Check(draft.GetType().GetProperty("SentAtUtc")!.GetValue(draft) == null
                && draft.GetType().GetProperty("RequestType")!.GetValue(draft)!.ToString() == "Plan", "Saving a typed draft preserves its type without inventing a timestamp");
            File.WriteAllText(file, File.ReadAllText(file).Replace("type=\"Resource\"", "type=\"FutureType\"", StringComparison.Ordinal));
            Program.Pump((Task)Call(model, "LoadAsync")!);
            var unknown = ((IEnumerable)model.GetType().GetProperty("RecentEntries")!.GetValue(model)!).Cast<object>().Single(entry => (string)entry.GetType().GetProperty("Text")!.GetValue(entry)! == "Resource");
            Check(unknown.GetType().GetProperty("RequestType")!.GetValue(unknown)!.ToString() == "PromptOnly", "Unrecognised optional request types fall back without dropping the prompt");
            Check(File.ReadAllText(game) == "unchanged game", "Prompt type persistence never changes the game");
        }

        private static void VerifyClose(string folder)
        {
            var main = (Window)Program.Create("MainWindowView");
            Program.Set(main, "_settings", Program.Create("AppSettings", Path.Combine(folder, "Workspace")));
            Program.Set(main, "_windowClosing", true);
            main.Position = new PixelPoint(-3000, 40);
            main.ShowActivated = false;
            main.Show();
            Program.Pump((Task)Program.Field(main, "_startupTask"));
            Program.Set(main, "_windowClosing", false);
            var projects = (IList)Program.Field(main, "_projects");
            object? other = null;

            for (var index = 0; index < 2; index++)
            {
                var gameFolder = Path.Combine(folder, "game-" + index);
                Directory.CreateDirectory(gameFolder);
                File.WriteAllText(Path.Combine(gameFolder, "game.html"), "private game");
                var files = Program.Create("ProjectFilesProxy", gameFolder, false);
                Program.Set(files, "_connected", true);
                Call(files, "PublishState");
                var project = Program.Create("ProjectSessionView", files);
                projects.Add(project);
                ((TextBox)Call(project, "get_Prompt")!).Text = "Unfinished game " + index;
                if (index == 0)
                    Program.Set(main, "_activeProject", project);
                else
                    other = project;
            }

            var blocked = Path.Combine(folder, "game-1", "studio");
            File.WriteAllText(blocked, "Blocked folder");
            main.Close();
            WaitUntil(() => (bool)Program.Field(main, "_closeConfirmationPending") == false);
            Check(main.IsVisible && projects.Cast<object>().All(item => ((Control)Call(item, "get_Workspace")!).IsEnabled),
                "One failed save keeps both editors available");
            File.Delete(blocked);
            var activities = other!.GetType().GetProperty("Activities")!.GetValue(other)!;
            Call(activities, "Begin", "active", "Offline agent", "Inactive game", "Private activity");
            var phase = activities.GetType().Assembly.GetType("GameStudio.App.DiffImportPhaseEnum")!;
            Call(activities, "SetState", "active", Enum.Parse(phase, "Rejected"), "Still listening");
            main.Close();
            WaitUntil(() => main.OwnedWindows.Any());
            var dialog = main.OwnedWindows.Single();
            Check(AutomationProperties.GetAutomationId(dialog) == "ApplicationCloseDialog" && dialog.Title == "Close Game Studio?", "Inactive game's listening activity blocks close for confirmation");
            main.Close();
            Check(main.OwnedWindows.Count() == 1, "Repeated close does not create duplicate dialogs");
            Button Choice(string text)
                => dialog.GetVisualDescendants().OfType<Button>().Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == text);
            Choice("Keep open").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(() => (bool)Program.Field(main, "_closeConfirmationPending") == false);
            Check(main.IsVisible && (bool)Program.Field(main, "_windowClosing") == false
                && (int)activities.GetType().GetProperty("ActiveCount")!.GetValue(activities)! == 1, "No keeps window and activity alive");
            main.Close();
            WaitUntil(() => main.OwnedWindows.Any());
            dialog = main.OwnedWindows.Single();
            Choice("Close app").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(() => main.IsVisible == false);
            Check(main.IsVisible == false, "Yes follows normal shutdown and closes");
            for (var index = 0; index < 2; index++)
            {
                var library = Program.Create("PromptLibraryModel");
                Call(library, "SetGamePath", Path.Combine(folder, "game-" + index, "game.html"));
                Program.Pump((Task)Call(library, "LoadAsync")!);
                Check((string)Call(Call(library, "get_Unfinished")!, "get_Text")! == "Unfinished game " + index,
                    "Each game retains its own text after shutdown");
            }
        }

        private static void WaitUntil(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (ready() == false)
            {
                if (DateTime.UtcNow >= deadline)
                    throw new TimeoutException("Close confirmation did not reach its expected state.");
                Program.Pump(Task.Delay(20));
            }
        }

        private static object? Call(object owner, string name, params object[] args)
            => owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(owner, args);

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}

