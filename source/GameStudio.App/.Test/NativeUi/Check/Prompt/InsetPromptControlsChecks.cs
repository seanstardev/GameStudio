using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class InsetPromptControlsChecks
    {
        public static void Run(bool allThemes = false)
        {
            CheckLayoutPreference();
            var input = new TextBox { Text = "A retained game brief\nwith a second line", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            var history = (Control)Program.Create("PromptHistoryView", input);
            var workspace = (Control)Program.Create("PromptWorkspaceView", input, history);
            var screenshot = (ToggleButton)Program.Create("StudioCheckBoxUI");
            screenshot.GetType().GetProperty("AlignPromptIndicator")!.SetValue(screenshot, true);
            screenshot.IsChecked = true;
            var bar = (Control)Program.Create("PostingBarView", Program.Create("SourceContextView"), screenshot);
            var assembly = workspace.GetType().Assembly;
            var modeType = assembly.GetType("GameStudio.App.PromptRequestModeEnum")!;
            var raised = new List<string>();
            var postEvent = bar.GetType().GetEvent("PostRequestedEvt")!;
            var value = Expression.Parameter(postEvent.EventHandlerType!.GetGenericArguments()[0]);
            Action<object> record = item => raised.Add(item.ToString()!);

            postEvent.AddEventHandler(bar, Expression.Lambda(postEvent.EventHandlerType,
                Expression.Invoke(Expression.Constant(record), Expression.Convert(value, typeof(object))), value).Compile());

            Call(bar, "AttachWorkspace", workspace);
            Call(bar, "SetAvailability", true, true);
            Call(bar, "SetLibraryAvailability", true);
            workspace.GetType().GetEvent("ChangedEvt")!.AddEventHandler(workspace, (Action)Synchronize);
            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = new SolidColorBrush(Color.Parse("#0B121D")) };
            Call(workspace, "SetToolbar", bar);
            Grid.SetRow(workspace, 1);
            layout.Children.Add(workspace);
            var owner = new Window { Width = 940, Height = 320, Content = layout, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            owner.Show();
            var original = input.Text;

            try
            {
                Synchronize();
                Program.Pump(Task.Delay(100));

                CheckLayouts(workspace, input, history, owner, bar);
                Program.Pump(Task.Delay(100));

                var themes = allThemes
                    ? new[] { "Default", "Midnight", "Forest", "Plum", "Ocean", "Copper", "Rose" }
                    : new[] { "Default", "Forest" };

                var project = (Button)Program.Field(bar, "_project");
                var plain = (Button)Program.Field(bar, "_plainPrompt");
                foreach (var theme in themes)
                {
                    assembly.GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { theme });
                    Call(bar, "SetAvailability", true, false);
                    Call(bar, "SetPromptAvailability", false);
                    Program.Pump(Task.Delay(300));
                    foreach (var action in new[] { project, plain })
                    {
                        var normal = (Control)Program.Field(action, "_normal");
                        var caption = normal.GetVisualDescendants().OfType<TextBlock>().Single();
                        var icons = normal.GetVisualDescendants().OfType<Viewbox>().Where(icon => icon.IsEffectivelyVisible).ToArray();
                        var expected = (ISolidColorBrush)action.Resources["ButtonForegroundDisabled"]!;

                        Check(caption.Foreground is ISolidColorBrush brush && brush.Color == expected.Color,
                            $"{theme} disabled {caption.Text} foreground {caption.Foreground} matches {expected.Color}");
                        Check(icons.Count(icon => icon.Opacity == 0.8) == 2 && icons.Count(icon => icon.Opacity == 1) == 1,
                            $"{theme} disabled icons dim once (opacities {string.Join(", ", icons.Select(icon => icon.Opacity))})");
                    }
                    Save(owner, "inset-disabled-" + theme + ".png");
                    Call(bar, "SetAvailability", true, true);
                    Call(bar, "SetPromptAvailability", true);
                }
                assembly.GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { "Default" });
                foreach (var state in new[] { "normal", "hover", "pressed" })
                {
                    foreach (var action in new[] { project, plain })
                    {
                        var classes = (IPseudoClasses)action.Classes;
                        classes.Set(":pointerover", state != "normal");
                        classes.Set(":pressed", state == "pressed");
                    }
                    Program.Pump(Task.Delay(60));
                    Save(owner, "prompt-light-" + state + ".png");
                    foreach (var action in new[] { project, plain })
                    {
                        var presenter = action.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>()
                            .First(item => item.Name == "PART_ContentPresenter");

                        Check(presenter.Background is DrawingBrush { Drawing: DrawingGroup layers }
                            && layers.Children.OfType<GeometryDrawing>().Any(layer => layer.Brush is RadialGradientBrush),
                            "Upload spotlight is present when " + state);
                        ((IPseudoClasses)action.Classes).Set(":pressed", false);
                        ((IPseudoClasses)action.Classes).Set(":pointerover", false);
                    }
                }
                var clear = (Button)Program.Field(history, "_clear");
                var save = (Button)Program.Field(history, "_save");
                var clearEnabled = clear.IsEnabled;
                var saveEnabled = save.IsEnabled;
                foreach (var enabled in new[] { false, true })
                {
                    clear.IsEnabled = enabled;
                    save.IsEnabled = enabled;
                    Program.Pump(Task.Delay(60));
                    foreach (var action in new[] { clear, save })
                    {
                        Check(action.Bounds.Height == 34 && ComposedAlignmentChecks.Audit(action, "prompt-action-" + enabled) == 0,
                            "Prompt action ink stays centred in the fixed 34-DIP button");
                    }
                    Save(owner, "prompt-centre-" + enabled + ".png");
                }
                clear.IsEnabled = clearEnabled;
                save.IsEnabled = saveEnabled;
                Check(!workspace.IsVisualAncestorOf(screenshot) && workspace.GetVisualDescendants().OfType<TextBox>().Count() == 1,
                    "One editor with explicit attachments replaces Include snap");
                Check(workspace.GetVisualDescendants().OfType<Button>().All(button => AutomationProperties.GetAutomationId(button)?.StartsWith("PromptTab-", StringComparison.Ordinal) != true),
                    "No request tab headings remain");
                Check(workspace.GetVisualDescendants().OfType<Button>().All(button => AutomationProperties.GetAutomationId(button) != "PromptUpload-Resource"),
                    "No new Resource request action remains");
                var mainRow = project.GetVisualDescendants().OfType<Panel>().Single(panel => panel.GetType().Name == "StudioIconCaptionView");
                var originalPosition = mainRow.TranslatePoint(default, project)!.Value;
                Call(bar, "SetResourcePreference", true);
                Program.Pump(Task.Delay(60));
                var warning = project.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Not recommended with this agent");

                Check(warning.IsEffectivelyVisible && warning.Bounds.Width <= project.Bounds.Width && project.IsEffectivelyEnabled
                    && plain.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text != warning.Text),
                    "Resource preference warns only on the project action and leaves it available");

                Save(owner, "prefer-resources.png");
                Check(mainRow.TranslatePoint(default, project) == originalPosition, $"Advisory preserves the normal icon, caption and upload position {originalPosition} vs {mainRow.TranslatePoint(default, project)}");
                var warningTop = warning.TranslatePoint(default, project)!.Value.Y;
                Check(warningTop >= originalPosition.Y + mainRow.Bounds.Height && warningTop + warning.Bounds.Height <= project.Bounds.Height,
                    "Advisory fits below the centred action inside the button");
                input.CaretIndex = 8;
                plain.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(raised.SequenceEqual(new[] { "PromptOnly" }), "Ask agent routes exactly once without a project request");
                project.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(raised.SequenceEqual(new[] { "PromptOnly", "Project" }), "Joystick Request changes uses the existing project handoff path");
                Check(input.CaretIndex == 8 && input.Text == original, "Direct actions preserve the draft and caret");
                Call(workspace, "SetPostingBusy", true);
                plain.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                project.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(raised.Count == 2 && !plain.IsEffectivelyEnabled && !project.IsEffectivelyEnabled, "Handoff locks both buttons");
                Call(bar, "SetTransferMode", Enum.Parse(modeType, "PromptOnly"));
                var plainSpinner = (Control)Program.Field(Program.Field(plain, "_normal"), "_spinner");
                Check(plainSpinner.IsVisible, "Ask agent has its own busy slot");
                Call(bar, "SetTransferMode", (object)null!);
                Call(workspace, "SetPostingBusy", false);
                foreach (var legacy in new[] { "Resource", "Plan" })
                {
                    Call(workspace, "SelectMode", Enum.Parse(modeType, legacy));
                    Check(Mode() == "Project", "Retired " + legacy + " selection cannot start a new request");
                }
                Call(workspace, "SetCreation", true, false, null!);
                Program.Pump(Task.Delay(50));
                Check(AutomationProperties.GetName(input) == "Create game", "Initial creation retains its specialised input context");
                Check(project.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Request changes"), "Creation uses the same Request changes caption");
                Check(plain.IsEffectivelyVisible && project.IsEffectivelyVisible, "Creation keeps both actions available");
                Check(project.CornerRadius == new CornerRadius(0, 0, 8, 8) && plain.CornerRadius == project.CornerRadius,
                    "Both creation actions have square tops and rounded bottoms");
                Save(owner, "inset-creation-actions.png");
                Check(warning.IsEffectivelyVisible, "The same advisory remains visible during creation");
                Call(bar, "SetResourcePreference", false);
                Check(warning.Parent == null, "Selecting a regular agent removes the advisory");

                Call(workspace, "SetCreation", false, false, null!);
                foreach (var width in new[] { 440, 940, 620 })
                {
                    owner.Width = width;
                    Program.Pump(Task.Delay(70));
                    Check(history.TranslatePoint(default, input)!.Value.Y + history.Bounds.Height <= 0
                        && bar.TranslatePoint(default, input)!.Value.Y >= input.Bounds.Height,
                        "Prompt menus sit above the editor and attachment controls below at " + width);
                    var menus = ((Grid)history).Children.OfType<Button>().ToArray();
                    Check(menus.Length == 3 && menus.All(menu => menu.Content is Grid caption
                        && caption.Children[0].IsVisible == (width == 940)
                        && caption.Children[1].IsVisible && caption.Children[2].IsVisible
                        && caption.Bounds.Width <= menu.Bounds.Width
                        && !string.IsNullOrEmpty(AutomationProperties.GetName(menu))),
                        "All three prompt menus switch together and keep their icons, chevrons and accessible names at " + width);
                    var picker = (Control)bar.GetType().GetProperty("ResourcePicker")!.GetValue(bar)!;
                    var detect = (Control)bar.GetType().GetProperty("ResourceMode")!.GetValue(bar)!;
                    var rail = (Control)Program.Field(workspace, "_controls");
                    Check(((Control)Program.Field(workspace, "_strip")).IsVisible == false,
                        "Empty attachment strip collapses at " + width);
                    var route = (CheckBox)bar.GetType().GetProperty("DirectAttachments")!.GetValue(bar)!;
                    var indicator = (Control)Program.Field(route, "_indicator");
                    var agent = (Viewbox)route.Content!;
                    var offset = agent.TranslatePoint(default, indicator)!.Value;
                    Check(Math.Abs(offset.X - indicator.Bounds.Width - 3) <= 0.5
                        && Math.Abs(offset.Y + agent.Bounds.Height / 2 - indicator.Bounds.Height / 2) <= 0.5,
                        "Agent glyph sits three DIP from the checkbox on the same centre line");
                    Check(route.TranslatePoint(default, picker)!.Value.X >= picker.Bounds.Width,
                        "Direct attachment follows Resources at " + width);
                    if (width >= 620)
                        Check(Math.Abs(route.TranslatePoint(default, rail)!.Value.X + route.Bounds.Width + 12) <= 1,
                            "Direct attachment respects the editor inset at " + width);
                    Check(((Button)Program.Field(bar, "_game")).Padding.Left == 12, "Classic keeps natural attachment padding at " + width);
                    Check(detect.IsVisible == false, "Auto detect stays hidden at " + width);
                    // Exercise the retired Auto detect control in its original toolbar configuration.
                    route.IsVisible = false;
                    detect.IsVisible = true;
                    owner.UpdateLayout();
                    Check(detect.TranslatePoint(default, picker)!.Value.X >= picker.Bounds.Width,
                        "Auto detect follows Resource at " + width);
                    Check(ComposedAlignmentChecks.Audit(detect, "auto-detect-" + width) == 0,
                        "Auto detect icon aligns with its caption at " + width);
                    CheckIndicator((CheckBox)detect);
                    var labels = bar.GetVisualDescendants().OfType<TextBlock>().ToArray();
                    var auto = labels.Single(item => item.Text == "Auto detect");
                    var baseline = auto.TranslatePoint(new Point(0, auto.Bounds.Height / 2), owner)!.Value.Y;
                    foreach (var name in new[] { "Game", "Snap", "Resources" })
                    {
                        var attachment = labels.Single(item => item.Text == name);
                        var centre = attachment.TranslatePoint(new Point(0, attachment.Bounds.Height / 2), owner)!.Value.Y;
                        Check(attachment.FontSize == auto.FontSize && Math.Abs(centre - baseline) <= 0.5,
                            "Auto detect shares the " + name + " caption baseline at " + width);
                    }

                    detect.IsVisible = false;
                    route.IsVisible = true;
                    owner.UpdateLayout();
                    foreach (var plainMode in new[] { false, true })
                    {
                        Program.Pump(Task.Delay(40));

                        var button = plainMode
                            ? plain
                            : project;

                        var expectedHeight = plainMode
                            ? 46
                            : 68;

                        var expectedTitle = plainMode
                            ? "Ask agent"
                            : "Request changes";

                        Check(button.Bounds.Height == expectedHeight && project.Bounds.Width > 160 && button.CornerRadius == new CornerRadius(0, 0, 8, 8), "Inset action keeps its height, square top and rounded bottom at width " + width);
                        var normal = (Control)Program.Field(button, "_normal");
                        var row = normal.GetVisualDescendants().OfType<Panel>().Single(panel => panel.GetType().Name == "StudioIconCaptionView");
                        if (plainMode)
                        {
                            var centre = plain.TranslatePoint(new Point(plain.Bounds.Width / 2, 0), project)!.Value.X;
                            Check(Math.Abs(centre - project.Bounds.Width / 2) <= 0.5 && plain.Bounds.Width < project.Bounds.Width
                                && Math.Abs(plain.Bounds.Width - row.Bounds.Width - 34) <= 1,
                                "Ask agent fits its content with even padding and stays centred at " + width);
                        }
                        Check(row.Children.Count == 3 && row.Children[0] is Viewbox && row.Children[1] is TextBlock text && text.Text == expectedTitle && row.Children[2] is Viewbox,
                            "Request changes is ordered mode icon, caption, upload icon");
                        Check(plain.TranslatePoint(default, project)!.Value.Y >= project.Bounds.Height
                            && save.TranslatePoint(default, plain)!.Value.Y >= plain.Bounds.Height
                            && clear.Bounds.Y == save.Bounds.Y && Math.Abs(clear.Bounds.Width - save.Bounds.Width) <= 1
                            && clear.Bounds.X == save.Bounds.Right + 7 && clear.Bounds.Right == project.Bounds.Width
                            && AutomationProperties.GetName(save) == "Save draft" && AutomationProperties.GetName(clear) == "Clear draft",
                            "Save and Clear share one row across the upload column with full accessible names");
                        var page = (Border)Program.Field(workspace, "_page");
                        var controls = (Control)Program.Field(workspace, "_controls");
                        var origin = controls.TranslatePoint(default, page)!.Value;

                        Check(origin.X == page.Bounds.Width && origin.Y + controls.Bounds.Height == page.Bounds.Height
                            && controls.TranslatePoint(default, history)!.Value.Y == 0
                            && history.Bounds.Width + 9 == page.Bounds.Width,
                            "Upload controls start beside the menus and align with the editor bottom");
                        Check(((Grid)((Border)controls).Child!).Children.Count == 3,
                            "Two upload buttons and one row of draft actions occupy the upload column");

                        Check(ComposedAlignmentChecks.Audit((Control)Program.Field(workspace, "_controls"), "inset-prompt-" + width + "-" + plainMode) == 0,
                            "Actual mode, caption and upload icon ink aligns with draft actions");
                        Save(owner, "inset-prompt-" + width + "-" + plainMode + ".png");
                    }
                }
                Call(bar, "SetAvailability", true, false);
                Call(bar, "SetPromptAvailability", false);
                Call(bar, "SetAgentBusy", true, Enum.Parse(modeType, "Project"));
                var label = (Control)Program.Field(project, "_normal");
                var spinner = (Control)Program.Field(label, "_spinner");
                var upload = (Control)Program.Field(label, "_icon");
                Program.Pump(Task.Delay(80));
                Check(project.IsEnabled == false && spinner.IsVisible && upload.IsVisible == false, "Busy agent replaces only the trailing upload icon");
                Save(owner, "prompt-project-busy.png");
                var arc = spinner.GetVisualDescendants().OfType<Path>().Single();
                Check(ReferenceEquals(arc.Stroke, project.Resources["ButtonForegroundDisabled"]), "Busy spinner uses the disabled theme colour");
                Check(!plain.IsEnabled && ((Control)Program.Field(Program.Field(plain, "_normal"), "_spinner")).IsVisible == false,
                    "Ask agent is disabled without a second spinner during a running change request");
                Call(bar, "SetAgentBusy", false, null!);
                Call(bar, "SetAvailability", true, true);
                Call(bar, "SetPromptAvailability", true);

                foreach (var theme in themes)
                {
                    assembly.GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { theme });
                    Program.Pump(Task.Delay(40));
                    Check(ComposedAlignmentChecks.Audit((Control)Program.Field(workspace, "_controls"), "inset-theme-" + theme) == 0, "Themed inset controls retain their actual ink alignment: " + theme);
                    Save(owner, "inset-prompt-theme-" + theme + ".png");
                }
                var secondInput = new TextBox { Text = "Another game's draft" };
                var secondWorkspace = (Control)Program.Create("PromptWorkspaceView", secondInput, Program.Create("PromptHistoryView", secondInput));
                Call(bar, "AttachWorkspace", secondWorkspace);
                Check(!workspace.IsVisualAncestorOf(project), "Shared upload action leaves the previous game");
                Call(bar, "AttachWorkspace", workspace);
                Synchronize();
                Check(Mode() == "Project" && input.Text == original && workspace.IsVisualAncestorOf(project), "Returning to a game retains its mode, draft and upload action");
                Check(raised.Count == 2, "Mode, theme, preference and workspace changes never post automatically");
            }
            finally
            {
                owner.Close();
                Call(bar, "AttachWorkspace", (object)null!);
                assembly.GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { "Default" });
            }

            string Mode()
                => workspace.GetType().GetProperty("SelectedMode")!.GetValue(workspace)!.ToString()!;

            void Synchronize()
            {
                Call(bar, "SetRequestMode", workspace.GetType().GetProperty("SelectedMode")!.GetValue(workspace)!);
                Call(bar, "SetPromptAvailability", true);
            }
        }

        private static void CheckLayoutPreference()
        {
            var folder = System.IO.Path.Combine(AppContext.BaseDirectory, "layout-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(folder);
            var path = System.IO.Path.Combine(folder, "settings.xml");

            try
            {
                var settings = Program.Create("AppSettings", folder);
                var mode = settings.GetType().Assembly.GetType("GameStudio.App.PromptLayoutEnum")!;

                string? Reload()
                    => Call(Program.Create("AppSettings", folder), "LoadPromptLayout")?.ToString();

                Check(Reload() == "Integrated", "Fresh workspaces start in Integrated");
                Call(settings, "SaveTheme", "Forest");
                Check(Reload() == "Integrated", "Existing settings without a layout start in Integrated");
                foreach (var name in new[] { "Sidebar", "Classic", "Integrated" })
                {
                    Check((bool)Call(settings, "TrySavePromptLayout", Enum.Parse(mode, name))! && Reload() == name,
                        name + " survives a fresh settings instance");
                    Check((string)Call(settings, "LoadTheme")! == "Forest", "Saving a layout preserves the theme");
                }

                System.IO.File.WriteAllText(path, System.IO.File.ReadAllText(path).Replace("Integrated", "Obsolete"));
                Check(Reload() == "Integrated", "An unknown layout silently falls back");
                var before = System.IO.File.ReadAllBytes(path);
                using (System.IO.File.Open(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None))
                {
                    Check(Reload() == "Integrated" && !(bool)Call(settings, "TrySavePromptLayout", Enum.Parse(mode, "Classic"))!,
                        "A locked preference file tolerates both read and write failure");
                }
                Check(before.SequenceEqual(System.IO.File.ReadAllBytes(path)), "A failed layout save preserves existing settings");
            }
            finally
            {
                System.IO.File.Delete(path);
                System.IO.Directory.Delete(folder);
            }
        }

        private static void CheckLayouts(Control workspace, TextBox input, Control history, Window owner, Control bar)
        {
            var draft = history.GetType().GetProperty("Draft")!.GetValue(history)!;
            var clear = (Button)Program.Field(history, "_clear");
            var game = history.GetType().Assembly.GetType("GameStudio.App.PromptAttachmentDto")!.GetProperty("Game")!.GetValue(null)!;
            var mode = history.GetType().Assembly.GetType("GameStudio.App.PromptLayoutEnum")!;
            var original = input.Text;

            void Set(string name)
            {
                Call(workspace, "SetLayout", Enum.Parse(mode, name));
                Program.Pump(Task.Delay(75));
            }

            void Click()
            {
                Check(clear.IsEnabled, "Draft action available");
                clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(75));
            }

            foreach (var name in new[] { "Integrated", "Sidebar", "Classic" })
            {
                Set(name);
                var height = input.Bounds.Height;
                input.Text = string.Join("\n", Enumerable.Range(1, 60));
                input.CaretIndex = input.Text.Length;
                Program.Pump(Task.Delay(75));
                var scroll = input.GetVisualDescendants().OfType<ScrollViewer>().First();
                scroll.Offset = new Vector(0, 110);
                Program.Pump(Task.Delay(75));
                var top = scroll.Offset.Y;
                Call(draft, "Add", game);
                Program.Pump(Task.Delay(75));
                Check(height - input.Bounds.Height >= 70 && top > 0 && Math.Abs(scroll.Offset.Y - top) < 2,
                    name + " retains the passage when attachments appear");
                input.Text = original;
                input.SelectionStart = 2;
                input.SelectionEnd = 6;
                Program.Pump(Task.Delay(75));
                var size = clear.Bounds.Size;
                var background = clear.Background;
                var border = clear.BorderBrush;
                Click();
                Check(string.IsNullOrEmpty(input.Text) && input.Bounds.Height == height && AutomationProperties.GetName(clear) == "Undo clear"
                    && Equals(background, clear.Background) && Equals(border, clear.BorderBrush)
                    && clear.Bounds.Size == size && (name == "Classic" || size == new Size(30, 48)),
                    name + " recovers editor space and keeps Undo in place");
                Click();
                Check(input.Text == original && input.SelectionStart == 2 && input.SelectionEnd == 6 && input.Bounds.Height < height,
                    name + " restores the selection, text and attachments");
                Click();
                input.Text = original;
                Check(AutomationProperties.GetName(clear) == "Clear draft", name + " typing retires Undo");
            }

            Click();
            Set("Integrated");
            Call(draft, "Add", game);
            Check(AutomationProperties.GetName(clear) == "Clear draft", "Attaching retires Undo after switching layout");
            var gameButton = (Button)Program.Field(bar, "_game");
            var snap = (Control)bar.GetType().GetProperty("SnapshotPicker")!.GetValue(bar)!;
            var resource = (Control)bar.GetType().GetProperty("ResourcePicker")!.GetValue(bar)!;
            var direct = (CheckBox)bar.GetType().GetProperty("DirectAttachments")!.GetValue(bar)!;
            Check(direct.IsChecked == false && direct.Content is Viewbox,
                "Direct attachment starts unchecked and shows only the agent icon");
            var project = (Button)Program.Field(bar, "_project");
            var plain = (Button)Program.Field(bar, "_plainPrompt");
            foreach (var width in new[] { 380, 440, 571, 620, 668, 673, 720, 721, 823, 840, 888, 946 })
            {
                owner.Width = width;
                foreach (var name in new[] { "Sidebar", "Integrated" })
                {
                    Set(name);
                    Check(clear.TranslatePoint(default, workspace)!.Value.X + clear.Bounds.Width <= workspace.Bounds.Width
                        && input.Bounds.Width > 250 && input.Bounds.Height > 45, name + " fits at " + width);
                    if (name == "Sidebar")
                    {
                        var menus = ((Grid)history).Children.OfType<Button>();
                        Check(menus.All(menu => ((Grid)menu.Content!).Children[0].IsVisible == (width >= 668)),
                            "Sidebar retains labels until upload captions need the space at " + width);
                    }

                    var previous = 0.0;
                    foreach (var control in new Control[] { gameButton, snap, resource, direct, plain, project })
                    {
                        var origin = control.TranslatePoint(default, workspace)!.Value;
                        var centre = origin.Y + control.Bounds.Height / 2;
                        Check(control.Bounds.Width > 0 && origin.X >= previous && Math.Abs(centre - (workspace.Bounds.Height - 28)) <= 2,
                            name + " keeps " + control.GetType().Name + " on one row at " + width);
                        previous = origin.X + control.Bounds.Width;
                    }
                    Check(previous <= workspace.Bounds.Width, name + " footer stays inside the pane");

                    var captions = bar.GetVisualDescendants().OfType<TextBlock>().Count(label => label.IsEffectivelyVisible
                        && label.Text is "Game" or "Snap" or "Resources");

                    var insets = new List<double>();
                    foreach (var upload in new[] { plain, project })
                    {
                        var label = (Grid)Program.Field(upload, "_normal");
                        var row = label.Children[0];
                        var left = row.TranslatePoint(default, upload)!.Value.X;
                        insets.Add(left);
                        insets.Add(upload.Bounds.Width - row.Bounds.Width - left);
                    }
                    Check(insets.Min() >= 1 && insets.Max() - insets.Min() <= 1.1,
                        name + " shares upload padding at " + width + " / " + string.Join(", ", insets));

                    var labelled = width >= 888 || name == "Integrated" && width >= 720;
                    if (labelled)
                        Check(gameButton.Padding.Left == 12 && ((Button)Program.Field(snap, "_capture")).Padding.Left == 12
                            && ((Button)Program.Field(resource, "_open")).Padding.Left == 12, name + " keeps natural padding at " + width);

                    Check(captions == (labelled
                        ? 3
                        : 0), name + " switches attachment captions together at " + width);
                    Check(((Control)Program.Field(snap, "_open")).IsEffectivelyVisible &&
                        ((Control)Program.Field(resource, "_open")).IsEffectivelyVisible, name + " retains both pickers");
                }
            }

            Click();
            input.Text = original;
            owner.Width = 940;
            Set("Classic");
            var save = (Button)Program.Field(history, "_save");
            Check(save.Bounds.Right < clear.Bounds.Left, "Returning to Classic separates Save and Clear");
        }

        private static void CheckIndicator(CheckBox box)
        {
            var indicator = (Control)Program.Field(box, "_indicator");
            var label = (Panel)box.Content!;
            var icon = label.Children.OfType<Viewbox>().Single();
            var caption = label.Children.OfType<TextBlock>().Single();
            var centre = indicator.TranslatePoint(new Point(0, indicator.Bounds.Height / 2), box)!.Value.Y;
            var iconCentre = icon.TranslatePoint(new Point(0, icon.Bounds.Height / 2), box)!.Value.Y;
            var textCentre = (double)caption.GetType().GetProperty("AlignmentCentre")!.GetValue(caption)!;
            var reference = caption.TranslatePoint(new Point(0, textCentre), box)!.Value.Y;
            Check(Math.Abs(centre - iconCentre - 1) < 0.1 && Math.Abs(centre - reference) <= 1.01,
                caption.Text + " checkbox square uses the lower pixel at the caption centre");
        }

        private static object? Call(object owner, string method, params object[] arguments)
            => owner.GetType().GetMethod(method)!.Invoke(owner, arguments);

        private static void Save(Window window, string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
            image.Render(window);
            image.Save(System.IO.Path.Combine(AppContext.BaseDirectory, name));
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
