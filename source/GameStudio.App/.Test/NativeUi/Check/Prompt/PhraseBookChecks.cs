using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class PhraseBookChecks
    {
        public static void Run()
        {
            VerifyUploadStates();
            var folder = Path.Combine(AppContext.BaseDirectory, "phrase-book-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            var game = Path.Combine(folder, "game.html");
            File.WriteAllText(game, "private untouched game");
            var model = Program.Create("PromptLibraryModel");
            Call(model, "SetGamePath", game);
            var projectInput = new TextBox { Text = "Project text", AcceptsReturn = true };
            var history = (Control)Program.Create("PromptHistoryView", projectInput, model);
            var workspace = (Control)Program.Create("PromptWorkspaceView", projectInput, history);
            Program.Pump((Task)Call(history, "InitializeAsync")!);
            var view = (Control)Program.Field(history, "_phraseBook");
            var dropdown = (Button)Program.Field(history, "_phraseOpen");
            var editor = (TextBox)Program.Field(view, "_input");
            var window = new Window { Content = workspace, Width = 820, Height = 720, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            window.Show();

            try
            {
                foreach (var origin in new[] { "_open", "_savedOpen", "_phraseOpen" })
                {
                    var opened = (Button)Program.Field(history, origin);
                    Click(opened);
                    foreach (var destination in new[] { "_open", "_savedOpen", "_phraseOpen" }.Where(name => name != origin))
                    {
                        var target = (Button)Program.Field(history, destination);
                        Program.Pump(Task.Delay(40));
                        window.UpdateLayout();
                        var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
                        var hit = window.InputHitTest(point) as Visual;
                        Check(hit == target || hit?.GetVisualAncestors().Contains(target) == true,
                            origin + " overlay allows the first click through to " + destination);
                        Click(target);
                        Check((bool)target.GetType().GetProperty("IsMenuOpen")!.GetValue(target)!
                            && (bool)opened.GetType().GetProperty("IsMenuOpen")!.GetValue(opened)! == false,
                            "One click switches " + origin + " to " + destination);
                        Click(opened);
                    }
                    Click(opened);
                }
                Click(dropdown);
                editor.Text = "The theme is Zelda Wind Waker";
                Program.Pump(Task.Delay(25));
                Check(((Control)Program.Field(view, "_rows")).IsEnabled == false
                    && ((Button)Program.Field(view, "_add")).IsEnabled == false
                    && ((Button)Program.Field(history, "_savedOpen")).IsEnabled == false,
                    "New phrase drafting disables list actions, Add and neighbouring menus");
                var cancel = (Button)Program.Field(view, "_cancel");
                Check(cancel.IsVisible && cancel.IsEnabled, "New phrase has an available Cancel action");
                Click(cancel);
                Check(editor.Text == "" && ((Button)Program.Field(history, "_savedOpen")).IsEnabled,
                    "Cancel new phrase clears the draft and restores neighbouring menus");
                editor.Text = "The theme is Zelda Wind Waker";
                Click((Button)Program.Field(view, "_save"));
                Wait();
                editor.Text = "Target steady 60fps!";
                Click((Button)Program.Field(view, "_save"));
                Wait();
                Check(Phrases().Length == 2 && editor.Text == "", "Save appends phrases and clears only the committed editor draft");
                var initialRows = (Panel)Program.Field(view, "_rows");
                var firstTick = initialRows.GetVisualDescendants().OfType<CheckBox>().First();
                firstTick.IsChecked = false;
                Click(firstTick);
                Wait();
                Check(((CheckBox)Program.Field(view, "_all")).IsChecked == null, "Header shows a partial selection");
                Click((Button)Program.Field(view, "_all"));
                Wait();
                var secondId = Value(Phrases()[1], "Id");
                Click((Button)Program.Field(view, "_all"));
                Wait();
                Check(Phrases().All(phrase => (bool)phrase.GetType().GetProperty("IsChecked")!.GetValue(phrase)! == false), "Header checkbox unticks every phrase");
                Click((Button)Program.Field(view, "_all"));
                Wait();
                Check(Phrases().All(phrase => (bool)phrase.GetType().GetProperty("IsChecked")!.GetValue(phrase)!), "Header checkbox ticks every phrase");
                var rows = (Panel)Program.Field(view, "_rows");
                var edits = rows.GetVisualDescendants().OfType<Button>().Where(button => AutomationProperties.GetName(button) == "Edit phrase").ToArray();
                Click(edits[1]);
                Check(editor.Text == "Target steady 60fps!", "Bottom-right edit action loads the existing phrase");
                Program.Pump(Task.Delay(25));
                Check(((Control)Program.Field(view, "_rows")).IsEnabled == false,
                    "Editing an existing phrase disables other phrase actions");
                editor.Text = "Target a steady 60fps!";
                Click((Button)Program.Field(view, "_save"));
                Wait();
                Check(Value(Phrases()[1], "Id") == secondId && Value(Phrases()[1], "Text") == "Target a steady 60fps!", "Saving an edit preserves phrase position and identity");
                var modes = workspace.GetType().Assembly.GetType("GameStudio.App.PromptRequestModeEnum")!;
                Call(workspace, "SelectMode", Enum.Parse(modes, "PromptOnly"));
                var prompt = (TextBox)workspace.GetType().GetProperty("ActiveInput")!.GetValue(workspace)!;
                prompt.Text = "A simple request";
                Call(dropdown, "OpenMenu");
                Program.Pump(Task.Delay(60));
                Check(rows.Children.OfType<Grid>().All(row => row.Bounds.Height == 60),
                    "Every phrase item has the same fixed 60px height as Recent and Saved");
                var tickControl = rows.GetVisualDescendants().OfType<CheckBox>().First();
                Check(tickControl.VerticalAlignment == Avalonia.Layout.VerticalAlignment.Center,
                    "Phrase checkboxes are vertically centred");
                var saveControl = (Button)Program.Field(view, "_save");
                var cancelControl = (Button)Program.Field(view, "_cancel");
                Check(saveControl.Bounds.Width == cancelControl.Bounds.Width
                    && saveControl.TranslatePoint(default, view)!.Value.Y < cancelControl.TranslatePoint(default, view)!.Value.Y
                    && editor.TranslatePoint(default, view)!.Value.X < saveControl.TranslatePoint(default, view)!.Value.X,
                    "Save and Cancel stack to the right of the phrase input");
                foreach (var name in new[] { "_open", "_savedOpen", "_phraseOpen" })
                {
                    var opener = (Button)Program.Field(history, name);
                    var caption = (Grid)opener.Content!;
                    Check(caption.Children[1].RenderTransform is RotateTransform turn && turn.Angle == 180,
                        name + " arrow points upward");
                }
                var preview = rows.GetVisualDescendants().OfType<TextBlock>().First(label => label.Text == "The theme is Zelda Wind Waker");
                preview.Text = string.Join(" ", Enumerable.Repeat("A deliberately long phrase preview that must stay inside its fixed-height row.", 9));
                Program.Pump(Task.Delay(30));
                preview.UpdateLayout();
                Check(preview.TextLayout.TextLines.Count == 2 && ((string)preview.GetType().GetProperty("PreviewText")!.GetValue(preview)!).EndsWith("…", StringComparison.Ordinal)
                    && rows.Children.OfType<Grid>().All(row => row.Bounds.Height == 60),
                    "Long phrase previews retain fixed row heights and ellipsis trimming");
                Check(rows.GetVisualDescendants().OfType<TextBlock>().Any(label => label.FontSize == 10 && label.Text!.Contains("just now", StringComparison.Ordinal)),
                    "Phrase rows display persisted timestamps in the same format as prompt rows");
                var popup = Program.Field(dropdown, "_popup");
                var surface = (Control)popup.GetType().GetProperty("Child")!.GetValue(popup)!;
                using (var bitmap = new RenderTargetBitmap(new PixelSize((int)surface.Bounds.Width, (int)surface.Bounds.Height)))
                {
                    bitmap.Render(surface);
                    bitmap.Save(Path.Combine(AppContext.BaseDirectory, "phrase-book.png"));
                }
                preview.Text = "The theme is Zelda Wind Waker";
                Click((Button)Program.Field(view, "_add"));
                Wait();
                Check(prompt.Text == "A simple request\n\nThe theme is Zelda Wind Waker.\nTarget a steady 60fps!" && ReferenceEquals(prompt, projectInput),
                    "Add appends selected phrases to the shared prompt, separated and punctuated correctly");
                Check(((IEnumerable)model.GetType().GetProperty("Recent")!.GetValue(model)!).Cast<object>().Any() == false,
                    "Adding phrases neither posts nor adds a recent prompt");

                Click(dropdown);
                var firstChoice = rows.GetVisualDescendants().OfType<CheckBox>().First();
                firstChoice.IsChecked = false;
                Click(firstChoice);
                Wait();

                var phraseButton = rows.GetVisualDescendants().OfType<Button>().First(button =>
                    AutomationProperties.GetName(button)?.StartsWith("Add phrase to prompt:", StringComparison.Ordinal) == true);

                var presenter = phraseButton.GetVisualDescendants().OfType<ContentPresenter>().First(item => item.Name == "PART_ContentPresenter");
                var normalBrush = presenter.Background;
                ((IPseudoClasses)phraseButton.Classes).Set(":pointerover", true);
                Program.Pump(Task.Delay(40));
                Check(Equals(presenter.Background, normalBrush) == false,
                    "Phrase text uses the same native button hover highlight as prompt entries");

                var phraseSurface = (Control)Program.Field(dropdown, "_popup").GetType().GetProperty("Child")!.GetValue(Program.Field(dropdown, "_popup"))!;
                using (var bitmap = new RenderTargetBitmap(new PixelSize((int)phraseSurface.Bounds.Width, (int)phraseSurface.Bounds.Height)))
                {
                    bitmap.Render(phraseSurface);
                    bitmap.Save(Path.Combine(AppContext.BaseDirectory, "phrase-book-hover.png"));
                }

                var savedPhrases = File.ReadAllText(Path.Combine(folder, "studio", "prompts.xml"));
                prompt.Text = "Click request";
                Click(phraseButton);
                Wait();
                Check(prompt.Text == "Click request\n\nThe theme is Zelda Wind Waker."
                    && (bool)dropdown.GetType().GetProperty("IsMenuOpen")!.GetValue(dropdown)! == false,
                    "Click inserts only that phrase, even when unchecked, and closes Phrase book");
                Check(File.ReadAllText(Path.Combine(folder, "studio", "prompts.xml")) == savedPhrases
                    && (bool)Phrases()[0].GetType().GetProperty("IsChecked")!.GetValue(Phrases()[0])! == false,
                    "Click insertion preserves stored phrases, timestamps and checkbox selections");

                Call(model, "Record", "A prompt preview with enough text to compare the recent and saved menu rows.");
                Program.Pump((Task)Call(model, "SaveAsync", "A prompt preview with enough text to compare the recent and saved menu rows.", false)!);
                foreach (var name in new[] { "_open", "_savedOpen" })
                {
                    var opener = (Button)Program.Field(history, name);
                    Click(opener);
                    Program.Pump(Task.Delay(30));
                    var menuPopup = Program.Field(opener, "_popup");
                    var menuSurface = (Control)menuPopup.GetType().GetProperty("Child")!.GetValue(menuPopup)!;

                    var expectedTitle = name == "_open"
                        ? "Recent prompts"
                        : "Saved prompts";

                    Check(menuSurface.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == expectedTitle && label.FontSize == 15),
                        expectedTitle + " has a matching title");

                    var panel = (Panel)Program.Field(history, name == "_open"
                        ? "_items"
                        : "_savedItems");

                    Check(panel.Children.OfType<Grid>().All(row => row.Bounds.Height == 60), expectedTitle + " uses matching fixed-height rows");
                    using var snapshot = new RenderTargetBitmap(new PixelSize((int)menuSurface.Bounds.Width, (int)menuSurface.Bounds.Height));
                    snapshot.Render(menuSurface);
                    snapshot.Save(Path.Combine(AppContext.BaseDirectory, name + "-menu.png"));
                    Call(opener, "CloseMenu");
                }
                Click(dropdown);
                var remove = rows.GetVisualDescendants().OfType<Button>().First(button => AutomationProperties.GetName(button) == "Delete phrase");
                Click(remove);
                Wait();
                Check(Phrases().Length == 1 && Value(Phrases()[0], "Id") == secondId, "Top-right X deletes exactly its own phrase");
                var reopened = Program.Create("PromptLibraryModel");
                Call(reopened, "SetGamePath", game);
                Program.Pump((Task)Call(reopened, "LoadAsync")!);
                var retained = ((IEnumerable)reopened.GetType().GetProperty("Phrases")!.GetValue(reopened)!).Cast<object>().Single();
                Check(Value(retained, "Id") == secondId && (bool)retained.GetType().GetProperty("IsChecked")!.GetValue(retained)!, "Deleted rows stay gone and the remaining tick survives a fresh model/session");
                using (var held = new FileStream(Path.Combine(folder, "studio", "prompts.xml"), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var tick = rows.GetVisualDescendants().OfType<CheckBox>().Single();
                    tick.IsChecked = false;
                    Click(tick);
                    Wait();
                    Check(rows.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked == true
                        && ((Control)Program.Field(view, "_error")).IsVisible,
                        "Failed checkbox persistence restores the displayed selection and keeps its error visible");
                }

                editor.Text = "Finish this save before close";
                Click((Button)Program.Field(view, "_save"));
                Call(history, "Reset");
                Wait();
                Program.Pump((Task)Call(reopened, "LoadAsync")!);
                Check(((IEnumerable)reopened.GetType().GetProperty("Phrases")!.GetValue(reopened)!).Cast<object>().Count() == 2,
                    "Closing the view drains an already queued phrase save without losing it");
            }
            finally
            {
                Call(history, "Reset");
                Wait();
                window.Close();
            }

            void Wait()
                => Program.Pump((Task)history.GetType().GetProperty("Completion")!.GetValue(history)!);

            object[] Phrases()
                => ((IEnumerable)model.GetType().GetProperty("Phrases")!.GetValue(model)!).Cast<object>().ToArray();
        }

        private static void VerifyUploadStates()
        {
            var camera = (Avalonia.Controls.Primitives.ToggleButton)Program.Create("StudioCheckBoxUI");
            var bar = (Control)Program.Create("PostingBarView", Program.Create("SourceContextView"), camera);
            ((Border)bar).Background = new SolidColorBrush(Color.Parse("#0B121D"));
            var input = new TextBox();
            var workspace = (Control)Program.Create("PromptWorkspaceView", input, Program.Create("PromptHistoryView", input));
            Call(bar, "AttachWorkspace", workspace);
            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            layout.Children.Add(bar);
            Grid.SetRow(workspace, 1);
            layout.Children.Add(workspace);
            var window = new Window { Content = layout, Width = 900, Height = 300, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            window.Show();

            try
            {
                Check(bar.IsVisualAncestorOf(camera) == false && workspace.IsVisualAncestorOf(camera),
                    "Screenshot preference is in the inset composer rather than the upper toolbar");
                var modes = bar.GetType().Assembly.GetType("GameStudio.App.PromptRequestModeEnum")!;
                foreach (var mode in new[] { "Project", "PromptOnly" })
                {
                    Call(bar, "SetAvailability", true, true);
                    Call(workspace, "SelectMode", Enum.Parse(modes, mode));
                    Call(bar, "SetRequestMode", Enum.Parse(modes, mode));
                    Call(bar, "SetLibraryAvailability", true);
                    Call(bar, "SetPromptAvailability", true);

                    var button = (Button)Program.Field(bar, mode == "Project"
                        ? "_project"
                        : "_plainPrompt");

                    var pseudo = (IPseudoClasses)button.Classes;
                    foreach (var state in new[] { "normal", "hover", "pressed", "disabled" })
                    {
                        button.IsEnabled = state != "disabled";
                        pseudo.Set(":pointerover", state is "hover" or "pressed");
                        pseudo.Set(":pressed", state == "pressed");
                        Program.Pump(Task.Delay(25));
                        var painted = button.GetVisualDescendants().OfType<ContentPresenter>().First(item => item.Name == "PART_ContentPresenter");

                        if (state == "disabled")
                            Check(painted.Background is ISolidColorBrush disabled && disabled.Color == ((ISolidColorBrush)button.Resources["ButtonBackgroundDisabled"]!).Color, mode + " keeps its disabled fill");
                        else
                        {
                            var expected = (mode, state) switch
                            {
                                ("Project", "normal") => ("#22744E", "#185539"),
                                ("Project", "hover") => ("#298458", "#1B6342"),
                                ("Project", "pressed") => ("#154C34", "#1B603F"),
                                ("PromptOnly", "normal") => ("#136687", "#104D69"),
                                ("PromptOnly", "hover") => ("#17799B", "#125C79"),
                                ("PromptOnly", "pressed") => ("#0C415A", "#105471"),
                                _ => throw new InvalidOperationException()
                            };

                            Check(painted.Background is DrawingBrush { Drawing: DrawingGroup layers }
                                && layers.Children.OfType<GeometryDrawing>().Any(layer => layer.Brush is RadialGradientBrush)
                                && layers.Children[0] is GeometryDrawing { Brush: LinearGradientBrush gradient } && gradient.GradientStops.Count == 2
                                && gradient.GradientStops[0].Color == Color.Parse(expected.Item1)
                                && gradient.GradientStops[1].Color == Color.Parse(expected.Item2),
                                mode + " paints the intended " + state + " upload gradient");
                        }
                        using var image = new RenderTargetBitmap(new PixelSize(900, 100));
                        image.Render(layout);
                        image.Save(Path.Combine(AppContext.BaseDirectory, "upload-" + mode + "-" + state + ".png"));
                    }
                    pseudo.Set(":pressed", false);
                    pseudo.Set(":pointerover", false);
                }
                foreach (var selected in new[] { false, true })
                {
                    camera.IsChecked = selected;
                    var cameraPseudo = (IPseudoClasses)camera.Classes;
                    foreach (var state in new[] { "normal", "hover", "pressed", "disabled" })
                    {
                        camera.IsEnabled = state != "disabled";
                        cameraPseudo.Set(":pointerover", state is "hover" or "pressed");
                        cameraPseudo.Set(":pressed", state == "pressed");
                        Program.Pump(Task.Delay(20));
                        var indicator = (Border)Program.Field(camera, "_indicator");
                        var check = (Control)Program.Field(camera, "_check");
                        var colour = (indicator.Background as ISolidColorBrush)?.Color;

                        Check(check.IsVisible == selected,
                            "Screenshot checkbox reflects its preference: " + state + ", checked=" + selected);
                        Check(colour.HasValue && colour.Value != Colors.White && colour.Value.R < 80,
                            "Screenshot indicator stays themed when " + state + ", checked=" + selected);

                        var expectedOpacity = state == "disabled"
                            ? 0.45
                            : 1;

                        Check(Math.Abs(camera.Opacity - expectedOpacity) < 0.01,
                            "Screenshot checkbox dims only when disabled: " + state);                    }
                    cameraPseudo.Set(":pressed", false);
                    cameraPseudo.Set(":pointerover", false);
                }

            }
            finally
            {
                window.Close();
            }
        }

        private static void Click(Button button)
            => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        private static object? Call(object owner, string name, params object[] arguments)
            => owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(owner, arguments);

        private static string Value(object owner, string name)
            => (string)owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
