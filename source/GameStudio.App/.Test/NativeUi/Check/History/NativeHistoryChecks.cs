using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class NativeHistoryChecks
    {
        public static void Run()
        {
            var source = new DirectoryInfo(AppContext.BaseDirectory);
            while (File.Exists(Path.Combine(source.FullName, "GameStudio.sln")) == false)
                source = source.Parent
                    ?? throw new DirectoryNotFoundException(
                        "The source checkout is missing.");

            var repo = source.FullName;
            var root = Path.Combine(AppContext.BaseDirectory, "native-history-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(root);
            Directory.CreateDirectory(Path.Combine(root, "Workspace", "games"));
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "index.html"), Path.Combine(root, "Data", "index.html"));
            var template = File.ReadAllBytes(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Template", "game-template.html"));
            File.WriteAllBytes(Path.Combine(root, "Data", "Template", "game-template.html"), template);
            var demo = Directory.CreateDirectory(Path.Combine(root, "Workspace", "demos", "Example"));
            File.WriteAllBytes(Path.Combine(demo.FullName, "game.html"), template);
            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));
            Program.Pump(workspace.CreateAsync("Fixture", template));
            Program.Pump(workspace.CreateAsync("Second", template));
            var opening = workspace.OpenAsync("Fixture");
            Program.Pump(opening);
            var seed = opening.Result;

            try
            {
                for (var index = 0; index < 3; index++)
                {
                    var patch = "*** Begin Patch\n*** Add File: agents_docs/native-" + index + ".md\n+Fixture " + index + "\n*** End Patch";

                    var preparation = seed.Session.PreparePatchAsync("diff-fixture-" + index, patch,
                        agent: index == 2
                            ? new HistoryAgentDto("Original history agent", "old-agent", "https://history-agent.invalid/", "favicon")
                            : null);

                    Program.Pump(preparation);
                    using var prepared = preparation.Result;
                    Program.Pump(prepared.CommitAsync());
                }
            }
            finally
            {
                Program.Pump(seed.CloseAsync());
            }

            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "Agent", "agent-reference.txt"), Path.Combine(root, "Data", "Agent", "agent-reference.txt"));
            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));

            FixtureFolders.Use(root);
            using (var bitmap = new RenderTargetBitmap(new PixelSize(16, 16)))
            {
                var artwork = new Border { Width = 16, Height = 16, Background = Brushes.Gold };
                artwork.Measure(new Size(16, 16));
                artwork.Arrange(new Rect(0, 0, 16, 16));
                bitmap.Render(artwork);
                var faviconCache = Assembly.Load("GameStudio.App").GetType("GameStudio.App.ProviderFaviconCache")!;
                faviconCache.GetMethod("Store")!.Invoke(null, new object?[] { new Uri("https://history-agent.invalid/"), null, bitmap });
            }
            Call(settings, "SaveOpenGames", root, new[] { "Fixture", "Second" }, "Fixture");
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));
            var agent = Program.Create("AgentDefinitionDto", "fixture", "Offline", "favicon", "https://workspace.invalid/", "No provider loaded", true, "", Array.Empty<string>());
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
                Program.Pump((Task)Program.Field(window, "_startupTask"), 60);
                var project = Program.Field(window, "_activeProject");
                var browser = (Control)Property(project, "Browser");
                var files = Property(project, "Files");
                var engine = Property(files, "Engine");
                var session = (ProjectSession)Property(engine, "Session");
                // This fixture hosts the window directly, bypassing EngineBridgeService startup.
                var records = (PrivateRecordStore)Property(engine, "PrivateRecords");
                records.UserPlanner ??= TestUserPlanner.Instance;
                session.DataPlanner ??= TestUserPlanner.Instance;
                var panels = (Control)Property(project, "Panels");
                var history = (Control)Property(project, "HistoryPane");
                Ready(browser);
                CheckExplorer(window, files, root);
                // WebView readiness and Avalonia layout are independent.
                window.UpdateLayout();
                var composer = (Control)Property(project, "Workspace");
                var panelBottom = panels.TranslatePoint(new Point(0, panels.Bounds.Height), window)!.Value.Y;
                var promptBottom = composer.TranslatePoint(new Point(0, composer.Bounds.Height), window)!.Value.Y;
                Check(Math.Abs(panelBottom - promptBottom) <= 1,
                    $"Lower tab outline aligns with the prompt workspace (panel {panelBottom}, prompt {promptBottom})");

                window.UpdateLayout();
                Program.Pump(Task.Delay(60));
                var divider = (Control)Program.Field(window, "_browserDivider");
                var dividerLine = divider.GetVisualDescendants().OfType<Border>().Single(item => item.Width == 1);
                var dividerX = dividerLine.TranslatePoint(new Point(dividerLine.Bounds.Width / 2, 0), window)!.Value.X;
                var agentPages = (Control)Program.Field(Program.Field(window, "_providers"), "_pages");
                var agentRight = agentPages.TranslatePoint(new Point(agentPages.Bounds.Width, 0), window)!.Value.X;
                var gameLeft = ((Control)Property(project, "GameFrame")).TranslatePoint(default, window)!.Value.X;
                Check(Math.Abs((dividerX - agentRight) - (gameLeft - dividerX)) <= 1,
                    "Main divider has equal visible spacing on the agent and game sides");

                void Confirm(bool accept)
                {
                    Wait(() => window.OwnedWindows.Any(item => AutomationProperties.GetAutomationId(item) == "HistoryConfirmationDialog"), "History confirmation opens");
                    var confirmation = window.OwnedWindows.Single(item => AutomationProperties.GetAutomationId(item) == "HistoryConfirmationDialog");
                    OverlayLoadingChecks.WaitReady(confirmation);
                    var action = Button(confirmation, "HistoryConfirmationConfirm");
                    Check(confirmation.GetVisualDescendants().OfType<Button>().All(button => AutomationProperties.GetAutomationId(button) != "HistoryConfirmationCancel"),
                        "History confirmation has no redundant Cancel action");
                    var back = Button(confirmation, "HistoryConfirmationBack");
                    Check(action.Parent is Grid actions && back.Parent == actions && back.IsDefault
                        && back.Bounds.Right < action.Bounds.Left && Math.Abs(action.Bounds.Width - back.Bounds.Width) <= 1
                        && Math.Abs(actions.Bounds.Width - action.Bounds.Right) <= 1 && back.Bounds.Left <= 1,
                        "History confirmation uses equal-width Back and action buttons with safe default");
                    using (var render = new RenderTargetBitmap(new PixelSize((int)confirmation.ClientSize.Width, (int)confirmation.ClientSize.Height)))
                    {
                        render.Render(confirmation);
                        render.Save(Path.Combine(AppContext.BaseDirectory, "history-confirmation.png"));
                    }
                    Click(confirmation, accept
                        ? "HistoryConfirmationConfirm"
                        : "HistoryConfirmationBack");
                    Program.Pump(Task.Delay(60));
                }

                void CheckPreview(HistoryDirectionEnum direction, int count, string? remainder)
                {
                    var show = history.GetType().Assembly.GetType("GameStudio.App.HistoryConfirmationView")!
                        .GetMethod("ShowAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

                    var summaries = Enumerable.Range(1, count).Select(index => "Preview " + index + " " + string.Concat(Enumerable.Repeat("Change the lighting in the upper gallery. ", 12)));
                    var task = (Task<bool>)show.Invoke(null, new object[] { history, direction, count, summaries })!;
                    Wait(() => window.OwnedWindows.Any(item => AutomationProperties.GetAutomationId(item) == "HistoryConfirmationDialog"), "Preview opens");
                    var dialog = window.OwnedWindows.Single(item => AutomationProperties.GetAutomationId(item) == "HistoryConfirmationDialog");
                    OverlayLoadingChecks.WaitReady(dialog);
                    var labels = dialog.GetVisualDescendants().OfType<TextBlock>().ToArray();
                    Check(labels.Count(label => label.Text == "The game will reload automatically.") == 1,
                        direction + " shows a single short reload note");
                    var shown = labels.Where(label => label.Text?.StartsWith("Preview ", StringComparison.Ordinal) == true).ToArray();
                    Check(shown.Length == Math.Min(count, 3) && shown.All(label => label.MaxLines == 2 && label.TextTrimming == TextTrimming.CharacterEllipsis),
                        direction + " limits long descriptions to three two-line previews");
                    Check(labels.SingleOrDefault(label => label.Text?.StartsWith("and ", StringComparison.Ordinal) == true)?.Text == remainder,
                        direction + " reports the correct remaining count for " + count + " changes");
                    using (var preview = new RenderTargetBitmap(new PixelSize((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height)))
                    {
                        preview.Render(dialog);
                        preview.Save(Path.Combine(AppContext.BaseDirectory, "history-preview-" + count + ".png"));
                    }

                    Confirm(false);
                    Program.Pump(task);
                    Check(task.Result == false, "Closing a preview leaves history unchanged");
                }

                int reloadsBefore()
                {
                    var current = session.ReadHistoryAsync();
                    Program.Pump(current);
                    return current.Result.Count(row => row.State == HistoryStateEnum.Applied);
                }

                Check(Property(files, "Engine") != null, "Native composition owns one engine for the real game");
                var entries = session.ReadHistoryAsync();
                Program.Pump(entries);
                var rows = entries.Result;
                Check(rows.Count == 3, "Existing journals load into native history without migration");
                Check(panels.GetVisualDescendants().OfType<Button>().Select(AutomationProperties.GetAutomationId)
                    .Contains("ProjectPanel-Activities"), "Activities is a named tab in the shared control");
                Click(panels, "ProjectPanel-History");
                Program.Pump(Task.Delay(100));
                Check(history.IsVisible, "History tab reveals the native card page");
                CheckPreview(HistoryDirectionEnum.Undo, 1, null);
                CheckPreview(HistoryDirectionEnum.Undo, 3, null);
                CheckPreview(HistoryDirectionEnum.Undo, 4, "and 1 other change");
                CheckPreview(HistoryDirectionEnum.Redo, 100, "and 97 other changes");
                foreach (var id in new[] { "NativeHistoryUndo", "NativeHistoryRedo" })
                {
                    var button = Button(history, id);
                    var label = (StackPanel)button.Content!;
                    Check(label.Children[0] is Viewbox { Width: 12, Height: 12 }
                        && label.Children[1] is TextBlock && button.HorizontalContentAlignment == Avalonia.Layout.HorizontalAlignment.Center,
                        "History action retains a centred SVG and caption: " + id);
                    Check(button.Bounds.Height == 26 && button.Height == ((Button)Program.Field(Property(project, "ActivityPane"), "_cancelAll")).Height,
                        "Undo and Redo match the compact Cancel all button height");
                }
                Check(Button(history, "NativeHistoryUndo").GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Undo") && Button(history, "NativeHistoryUndo").IsEnabled == false,
                    "Undo has no implicit one-item selection");
                Click(history, "HistoryPin-" + rows[0].Name);
                var initialCards = (IDictionary)Program.Field(history, "_cards");
                Check(((Border)initialCards[rows[0].Name]!).Opacity == 0.5 && ((Border)initialCards[rows[1].Name]!).Opacity == 1,
                    "Unpinning newest dims only that change and retains the older pinned range");
                var newestPin = Button(history, "HistoryPin-" + rows[0].Name);
                Check(newestPin.IsVisible && newestPin.IsEnabled && ((Control)newestPin.Content!).IsVisible == false,
                    "An unpinned card keeps its clickable empty button and hides only the graphic");
                Check(newestPin.Opacity == 1 && newestPin.GetVisualAncestors().OfType<Control>().All(control => control.Opacity == 1),
                    "The empty repin button stays fully bright outside the dimmed card subtree");
                Click(history, "HistoryPin-" + rows[0].Name);
                Check(Button(history, "NativeHistoryUndo").IsEnabled == false
                    && initialCards.Values.Cast<Border>().All(card => card.Opacity == 1)
                    && ((Control)newestPin.Content!).IsVisible,
                    "Repinning the newest card clears Undo and restores its pin graphic");
                Check(history.GetVisualDescendants().OfType<Button>().All(button => Equals(button.Content, "Reset pins") == false),
                    "Repinning uses the card buttons without a Reset pins workaround");
                Click(history, "HistoryPin-" + rows[0].Name);
                Click(history, "HistoryPin-" + rows[2].Name);
                Check(((IEnumerable)Call(history, "Range", HistoryDirectionEnum.Undo)!).Cast<string>()
                    .SequenceEqual(rows.Select(row => row.Name)), "Unpinning an older card extends the ordered batch across newer cards");
                Click(history, "HistoryPin-" + rows[1].Name);
                Check(((IEnumerable)Call(history, "Range", HistoryDirectionEnum.Undo)!).Cast<string>().SequenceEqual(new[] { rows[0].Name })
                    && initialCards.Values.Cast<Border>().Count(card => card.Opacity == 0.5) == 1,
                    "Repinning the middle card keeps only the newer prefix selected for Undo");
                Call(history, "SetVertical", true);
                Program.Pump(Task.Delay(60));
                Click(history, "HistoryPin-" + rows[0].Name);
                Check(Button(history, "NativeHistoryUndo").IsEnabled == false,
                    "The same empty-button repin clears selection after vertical reflow");
                Call(history, "SetVertical", false);
                Program.Pump(Task.Delay(60));
                Click(history, "HistoryPin-" + rows[0].Name);
                Click(history, "NativeHistoryUndo");
                Confirm(false);
                Check(reloadsBefore() == 3, "Cancel confirmation preserves all applied history");
                Click(history, "HistoryPin-" + rows[^1].Name);
                var cards = (IDictionary)Program.Field(history, "_cards");
                Check(cards.Values.Cast<Border>().All(card => card.Opacity == 0.5), "Selecting oldest applied card dims the whole inclusive Undo range");
                Check(Button(history, "NativeHistoryUndo").GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Undo"), "Undo caption remains concise; confirmation supplies count");
                Check(window.OwnedWindows.All(item => AutomationProperties.GetAutomationId(item) != "HistoryDetailsDialog"),
                    "Pin selection does not open the history overlay");
                var selected = Program.Field(history, "_selected");
                var bodyButton = Button(history, "HistoryDetails-" + rows[0].Name);
                var newestCard = (Border)cards[rows[0].Name]!;
                var historyTime = newestCard.GetVisualDescendants().OfType<TextBlock>().Single(item => AutomationProperties.GetAutomationId(item) == "HistoryDateTime");
                Check(newestCard.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text == "Game update")
                    && newestCard.GetVisualDescendants().OfType<Control>().Any(item => AutomationProperties.GetAutomationId(item) == "HistoryKindIcon"),
                    "Regular history displays Game update with a leading vector icon");
                Check(historyTime.TranslatePoint(default, newestCard)!.Value.X == 10
                    && bodyButton.TranslatePoint(default, newestCard)!.Value.Y > historyTime.TranslatePoint(default, newestCard)!.Value.Y + historyTime.Bounds.Height
                    && bodyButton.Bounds.Height < newestCard.Bounds.Height - 40,
                    "History hover target excludes its left-aligned header metadata and footer");
                var bodyClasses = (IPseudoClasses)bodyButton.Classes;
                var bodyPresenter = bodyButton.GetVisualDescendants().OfType<ContentPresenter>().First(item => item.Name == "PART_ContentPresenter");
                var highlight = (ISolidColorBrush)bodyButton.Resources["ButtonBackgroundPointerOver"]!;

                Check(highlight.Color.A == 0x14 && highlight.Opacity > 0, "History hover uses the translucent theme highlight");
                bodyClasses.Set(":pointerover", false);
                Wait(() => bodyPresenter.Background is not ISolidColorBrush idle || idle.Color != highlight.Color,
                    "The history body is unhighlighted at rest", 2);
                bodyClasses.Set(":pointerover", true);
                Wait(() => bodyPresenter.Background is ISolidColorBrush hover && hover.Color == highlight.Color && hover.Opacity > 0,
                    "The history body paints a visible hover highlight through the actual Fluent template", 2);

                using (var hoverImage = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height)))
                {
                    hoverImage.Render(window);
                    hoverImage.Save(Path.Combine(AppContext.BaseDirectory, "native-history-hover.png"));
                }
                bodyClasses.Set(":pointerover", false);
                Click(history, "HistoryDetails-" + rows[0].Name);
                Wait(() => window.OwnedWindows.Any(item => AutomationProperties.GetAutomationId(item) == "HistoryDetailsDialog"), "History information overlay opens");
                Check(Equals(selected, Program.Field(history, "_selected")), "History body opens information without changing the pinned range");
                var dialog = window.OwnedWindows.Single(item => AutomationProperties.GetAutomationId(item) == "HistoryDetailsDialog");
                OverlayLoadingChecks.WaitReady(dialog);
                Check(dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Update details"), "History uses the shared read-only details surface");
                var labels = dialog.GetVisualDescendants().OfType<TextBlock>();
                var note = labels.Single(text => text.Text?.StartsWith("Captured details.", StringComparison.Ordinal) == true);
                var heading = labels.Single(text => text.Text == "Patch contents");
                var noteCentre = note.TranslatePoint(new Point(0, note.Bounds.Height / 2), dialog)!.Value;
                var headingCentre = heading.TranslatePoint(new Point(0, heading.Bounds.Height / 2), dialog)!.Value;
                Check(Math.Abs(noteCentre.Y - headingCentre.Y) <= 1, "History note and patch heading share a centre line");
                var copyPatch = Button(dialog, "HistoryCopyPatch");
                Check(copyPatch.Parent is Grid pane && Math.Abs(copyPatch.Bounds.Right - pane.Bounds.Width) < 1
                    && dialog.GetVisualDescendants().OfType<Button>().All(button => AutomationProperties.GetAutomationId(button) != "HistoryDetailsBack"),
                    "Copy patch aligns with the right edge of the file pane without a Back footer");
                Check(dialog.GetVisualDescendants().OfType<SelectableTextBlock>().Any(text => text.Text == "Codex V4A"),
                    "History overlay displays the actual accepted patch format from XML metadata");
                Check(dialog.GetVisualDescendants().OfType<Border>().Any(item => AutomationProperties.GetAutomationId(item) == "HistoryAgentIdentity")
                    && dialog.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text == "Original history agent"),
                    "History details show the captured agent in an outlined identity pill");
                Check(dialog.GetVisualDescendants().OfType<Image>().Any(image => image.Source != null)
                    && newestCard.GetVisualDescendants().OfType<Control>().Any(item => AutomationProperties.GetAutomationId(item) == "HistoryAgentLogo"),
                    "History details and the change card reuse available agent artwork");
                using (var detailsImage = new RenderTargetBitmap(new PixelSize((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height)))
                {
                    detailsImage.Render(dialog);
                    detailsImage.Save(Path.Combine(AppContext.BaseDirectory, "native-history-details-real.png"));
                }
                dialog.Close();
                Program.Pump(Task.Delay(60));
                var gamePath = Path.Combine(root, "Workspace", "games", "Fixture", "game.html");
                var appliedBytes = File.ReadAllBytes(gamePath);
                var reloads = 0;
                browser.GetType().GetEvent("GameStartupChangedEvt")!.AddEventHandler(browser, (Action<string>)(message =>
                {
                    if (message.StartsWith("Game startup loading", StringComparison.Ordinal))
                        reloads++;
                }));
                Click(history, "NativeHistoryUndo");
                Confirm(true);
                Wait(() => (bool)Property(project, "HistoryBusy") == false, "Undo range finishes");
                Ready(browser);
                entries = session.ReadHistoryAsync();
                Program.Pump(entries);
                Check(entries.Result.All(row => row.State == HistoryStateEnum.Undone), "Native Undo commits all selected entries");
                Check(File.ReadAllBytes(gamePath).SequenceEqual(appliedBytes) == false, "Undo changes the saved game on disk");
                Check(reloads == 1, "An Undo range reloads the game exactly once");
                Check(Button(history, "NativeHistoryRedo").IsEnabled == false,
                    "Undo creates visible Redo cards without implicitly selecting a restoration");
                Click(history, "HistoryPin-" + rows[0].Name);
                Check(Button(history, "NativeHistoryRedo").GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Redo (3)"),
                    "Redo caption counts the complete pinned restoration chain");
                Click(history, "NativeHistoryRedo");
                Confirm(false);
                Check(reloads == 1 && Button(history, "NativeHistoryRedo").IsEnabled
                    && ((IEnumerable)Call(history, "Range", HistoryDirectionEnum.Redo)!).Cast<string>().Count() == 3,
                    "Cancelling Redo preserves its explicit selection and performs no reload");
                Click(history, "HistoryPin-" + rows[1].Name);
                Check(((IEnumerable)Call(history, "Range", HistoryDirectionEnum.Redo)!).Cast<string>().SequenceEqual(new[] { rows[2].Name }),
                    "Toggling a selected Redo card shrinks its ordered restoration prefix");
                Click(history, "HistoryPin-" + rows[0].Name);
                Click(history, "NativeHistoryRedo");
                Confirm(true);
                Wait(() => (bool)Property(project, "HistoryBusy") == false, "Redo range finishes");
                Ready(browser);
                entries = session.ReadHistoryAsync();
                Program.Pump(entries);
                Check(entries.Result.Count == 3 && entries.Result.All(row => row.State == HistoryStateEnum.Applied),
                    "Redo reapplies all three committed entries");
                Check(File.ReadAllBytes(gamePath).SequenceEqual(appliedBytes), "Redo restores the exact pre-Undo game bytes");
                Check(reloads == 2, "A Redo range adds one reload rather than one per entry");
                Click(history, "HistoryPin-" + rows[0].Name);
                var activities = Property(project, "Activities");
                var lease = (ProjectActivityLease)Call(engine, "AdmitActivity")!;
                Call(engine, "AdoptActivity", "fixture-listening", lease);
                Call(activities, "Begin", "fixture-listening", "Offline", "Fixture", "Waiting for a reply");
                Check(Button(history, "NativeHistoryUndo").IsEnabled == false, "A listening activity disables native Undo");
                var tabSpinner = (Control)Program.Field(panels, "_activitySpinner");
                var tabSpinTimer = (Avalonia.Threading.DispatcherTimer)Program.Field(tabSpinner, "_timer");
                Check(tabSpinner.IsVisible && tabSpinTimer.IsEnabled,
                    "Activities tab keeps its spinner while an activity runs, even with History selected");
                var lockedPin = Button(history, "HistoryPin-" + rows[0].Name);
                Check(lockedPin.IsEnabled == false && ToolTip.GetShowOnDisabled(lockedPin)
                    && ToolTip.GetTip(lockedPin)?.ToString()?.Contains("active activity", StringComparison.Ordinal) == true,
                    "Disabled history pins explain the activity lock and allow tooltips while disabled");
                var lockedSelection = Program.Field(history, "_selected");
                lockedPin.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                Check(Equals(lockedSelection, Program.Field(history, "_selected")),
                    "A blocked pin cannot change the selected range through a programmatic click");
                var blocked = (Task<ProjectMutationResultDto>)Call(browser, "ChangeHistoryAsync", HistoryDirectionEnum.Undo, new[] { rows[0].Name })!;

                try
                {
                    Program.Pump(blocked);
                    throw new InvalidOperationException(
                        "Programmatic Undo incorrectly bypassed activity admission.");
                }
                catch (InvalidOperationException error) when (error.Message.Contains("activit", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine("PASS Engine admission blocks programmatic Undo during an activity");
                }
                Call(activities, "Reset");
                Click(panels, "ProjectPanel-History");
                Check(Button(history, "NativeHistoryUndo").IsEnabled, "Removing the activity releases its history lease");
                Check(tabSpinner.IsVisible == false && tabSpinTimer.IsEnabled == false,
                    "Activities tab stops and hides its spinner after the last active activity ends");
                Check(lockedPin.IsEnabled && ToolTip.GetTip(lockedPin)?.ToString()?.StartsWith("Repin", StringComparison.Ordinal) == true,
                    "Finishing the activity restores the pin action tooltip");
                Call(activities, "Begin", "resource-spinner-fixture", "Offline", "Fixture", "Collect an image");
                Call(activities, "SetResourceState", "resource-spinner-fixture", "ready", "Ready to save");
                Check(tabSpinner.IsVisible && tabSpinTimer.IsEnabled && Button(history, "NativeHistoryUndo").IsEnabled,
                    "Ready resources keep the Activities tab spinner without acquiring a patch history lock");
                Call(panels, "SetActive", false);
                Check(tabSpinTimer.IsEnabled == false, "Hidden project panels stop the tab spinner timer");
                Call(panels, "SetActive", true);
                Check(tabSpinTimer.IsEnabled, "Returning to the pending resource restarts the tab spinner");
                Call(activities, "SetResourceState", "resource-spinner-fixture", "succeeded", "Saved");
                Check(tabSpinner.IsVisible == false && tabSpinTimer.IsEnabled == false,
                    "A completed resource no longer counts towards the Activities tab spinner");
                Call(activities, "Dismiss", "resource-spinner-fixture");
                Click(panels, "ProjectPanel-History");
                Program.Pump(Task.Delay(30));
                selected = Program.Field(history, "_selected");
                var other = ((IList)Program.Field(window, "_projects")).Cast<object>().Single(item => (string)Property(item, "Name") == "Second");
                Program.Pump((Task)Call(window, "ActivateGameAsync", other)!, 30);
                var body = "*** Begin Patch\n*** Add File: agents_docs/background.md\n+Background history\n*** End Patch";
                Program.Pump((Task<string>)Call(browser, "ApplyDiffAsync", "diff-background", body, "Fixture")!, 30);
                Check(ReferenceEquals(other, Program.Field(window, "_activeProject")), "A background history update never switches games");
                Check((bool)Property(project, "Unread") == false, "A background history update never flashes its game tab");
                Check((bool)Program.Field(panels, "_historyPending"), "Background History retains its internal pending indication");
                var attention = (Avalonia.Threading.DispatcherTimer)Program.Field(Program.Field(panels, "_historyHeader"), "_attention");
                Check(attention.IsEnabled == false, "An inactive game's pending header does not run an animation timer");
                Program.Pump((Task)Call(window, "ActivateGameAsync", project)!, 30);
                Program.Pump(Task.Delay(60));
                Check(history.IsVisible && (bool)Program.Field(panels, "_historyPending") == false,
                    "Returning to an already-selected History page reveals pending content without another click");
                Click(panels, "ProjectPanel-History");
                Program.Pump(Task.Delay(100));
                Check((bool)Program.Field(panels, "_historyPending") == false, "Viewing History acknowledges and reveals its pending change");
                Check(Equals(selected, Program.Field(history, "_selected")), "A new committed history entry preserves the selected range anchor");
                var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                image.Render(window);
                image.Save(Path.Combine(AppContext.BaseDirectory, "native-history-real.png"));
                image.Dispose();
                Check(history.GetVisualDescendants().OfType<Button>().All(button => AutomationProperties.GetAutomationId(button)?.StartsWith("ActivityDismiss", StringComparison.Ordinal) != true),
                    "History cards have no activity close action");
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                Check(((Border)Property(project, "GameFrame")).Padding == new Thickness(0)
                    && Evaluate(core, "getComputedStyle(document.getElementById('workspace')).paddingTop==='0px' && getComputedStyle(document.getElementById('workspace')).paddingLeft==='0px'").GetBoolean(),
                    "Native and hosted HTML game padding are removed");
                Check(FrameGeometryChecks.HasBottomMask(browser), "Actual WebView HWND masks only the bottom corners without a bottom gutter");
                var probe = Evaluate(core, "await window.gameStudioDesktop.request('engine',{command:'list',projectName:'Fixture'})");
                Check(probe.GetProperty("ok").GetBoolean() == false,
                    "The thin wrapper cannot read or operate native history through a compatibility route");
                var sourceReloads = reloads;
                Program.Pump((Task<string>)Call(browser, "ApplyDiffAsync", "diff-background", body, "Fixture")!, 30);
                Check(reloads == sourceReloads, "A durable duplicate patch never unloads or reloads the game");
                var frameSession = (string)Program.Field(browser, "_gameStartupSession");

                var saveJson = JsonSerializer.Serialize(new
                {
                    channel = "gamestudio.storage/v1", sessionId = frameSession, requestId = "native-private-save",
                    action = "save", kind = "user", key = "slot-2", payload = new { score = 7 }, expectedRevision = (string?)null, receipt = true
                });

                var storage = Storage(saveJson);
                var replay = Storage(saveJson);
                if (!storage.GetProperty("ok").GetBoolean() && storage.TryGetProperty("error", out var saveError))
                    throw new InvalidOperationException("Fixture private save rejected: " + saveError);
                Check(storage.GetProperty("ok").GetBoolean() && storage.GetRawText() == replay.GetRawText(),
                    "Native private saves replay their exact confirmed receipt rather than writing again");

                var acknowledgement = JsonSerializer.Serialize(new
                {
                    channel = "gamestudio.storage/v1", sessionId = frameSession, requestId = "ack-private",
                    action = "ack", targetRequestId = "native-private-save"
                });

                var operationGate = (System.Threading.SemaphoreSlim)Property(project, "ApplicationGate");
                Program.Pump(operationGate.WaitAsync());

                try
                {
                    var ack = Storage(acknowledgement, true);
                    Check(ack.GetProperty("result").GetProperty("acknowledged").GetBoolean(),
                        "Receipt acknowledgements complete without waiting behind the mutation gate");
                }
                finally
                {
                    operationGate.Release();
                }

                var unicodePayload = new string('界', 200000);
                for (var index = 0; index < 8; index++)
                {
                    var largeSave = JsonSerializer.Serialize(new
                    {
                        channel = "gamestudio.storage/v1", sessionId = frameSession, requestId = "large-user-" + index,
                        action = "save", kind = "user", key = "large-" + index, payload = unicodePayload,
                        expectedRevision = (string?)null, receipt = true
                    });

                    Check(Storage(largeSave).GetProperty("ok").GetBoolean(), "A bounded Unicode User record is saved");
                }

                var initialBatch = Storage(JsonSerializer.Serialize(new
                {
                    channel = "gamestudio.storage/v1", sessionId = frameSession, requestId = "large-initial", action = "ready"
                }));

                Check(initialBatch.GetProperty("ok").GetBoolean()
                    && initialBatch.GetProperty("result").GetProperty("records").GetArrayLength() == 0,
                    "Initial storage does not preload unrelated private User slots");

                for (var index = 0; index < 8; index++)
                {
                    var loaded = Storage(JsonSerializer.Serialize(new
                    {
                        channel = "gamestudio.storage/v1", sessionId = frameSession, requestId = "read-large-user-" + index,
                        action = "read", kind = "user", key = "large-" + index
                    }));

                    Check(loaded.GetProperty("ok").GetBoolean()
                        && loaded.GetProperty("result").GetProperty("payload").GetString() == unicodePayload,
                        "Explicit User reads preserve the complete Unicode payload");
                }

                var historyRows = session.ReadHistoryAsync();
                Program.Pump(historyRows);
                Check(historyRows.Result.Count == 4, "Private player saves do not enter diff history");

                var authoredJson = JsonSerializer.Serialize(new
                {
                    channel = "gamestudio.storage/v1", sessionId = frameSession, requestId = "native-authored-save",
                    action = "save", kind = "data", key = "native-layout", payload = new { placed = 3 },
                    expectedRevision = (string?)null, receipt = true
                });

                storage = Storage(authoredJson);
                Check(storage.GetProperty("ok").GetBoolean() && storage.GetProperty("result").GetProperty("record").GetProperty("payload").GetProperty("placed").GetInt32() == 3,
                    "Native authored save returns the persisted envelope and revision");
                Check(reloads == sourceReloads, "An ordinary authored save keeps the live game frame");
                historyRows = session.ReadHistoryAsync();
                Program.Pump(historyRows);
                Check(historyRows.Result.Count == 5 && historyRows.Result[0].Kind == "data", "Authored saves join the same native history list");
                var editorExpand = "HistoryExpand-" + historyRows.Result[0].Name;
                Wait(() => history.GetVisualDescendants().OfType<Button>().Any(item => AutomationProperties.GetAutomationId(item) == editorExpand),
                    "Authored editor history starts as a compact standalone card");
                Click(history, editorExpand);
                Wait(() => history.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text == "Data update"),
                    "Authored save history displays a Data update heading");
                var aider = "agents_docs/background.md\n<<<<<<< SEARCH\nBackground history\n=======\nEdited background history\n>>>>>>> REPLACE";
                var validation = (Task)Call(browser, "ValidateDiffAsync", "diff-aider-native", aider, System.Threading.CancellationToken.None)!;
                Program.Pump(validation);
                Check((bool)Property(Property(validation, "Result"), "Valid"), "Aider validates through the native canonical parser");
                Click(panels, "ProjectPanel-Activities");
                Program.Pump((Task<string>)Call(browser, "ApplyDiffAsync", "diff-aider-native", aider, "Fixture")!, 30);
                Ready(browser);
                Check(history.IsVisible, "A current-game commit selects History behind the temporary apply cover");

                var stale = Evaluate(core, "await window.gameStudioDesktop.request('engine'," + JsonSerializer.Serialize(new
                {
                    command = "storage", projectName = "Fixture", json = saveJson
                }) + ")");

                Check(stale.GetProperty("ok").GetBoolean() && stale.GetProperty("value").ValueKind == JsonValueKind.Null,
                    "A replaced game frame cannot reuse its old save session or receipt");
                var scroller = Property(Property(history, "Page"), "Scroller");
                var rail = (Avalonia.Controls.Primitives.ScrollBar)Property(scroller, "Rail");
                var undoPoint = Button(history, "NativeHistoryUndo").TranslatePoint(default, window)!.Value;
                rail.Value = rail.Maximum;
                Program.Pump(Task.Delay(60));
                Check(rail.IsVisible && rail.Bounds.Height == 6
                    && Button(history, "NativeHistoryUndo").TranslatePoint(default, window)!.Value == undoPoint,
                    "The permanent thin rail scrolls cards while the left controls stay fixed");
                var newest = session.ReadHistoryAsync();
                Program.Pump(newest);
                Click(history, "HistoryDetails-" + newest.Result[0].Name);
                Wait(() => window.OwnedWindows.Any(item => AutomationProperties.GetAutomationId(item) == "HistoryDetailsDialog"), "Details opens before a concurrent history update");
                dialog = window.OwnedWindows.Single(item => AutomationProperties.GetAutomationId(item) == "HistoryDetailsDialog");
                OverlayLoadingChecks.WaitReady(dialog);
                var overlayPatch = "*** Begin Patch\n*** Add File: agents_docs/during-overlay.md\n+Overlay remains open\n*** End Patch";
                Program.Pump((Task<string>)Call(browser, "ApplyDiffAsync", "diff-overlay", overlayPatch, "Fixture")!, 30);
                Check(dialog.IsVisible && (bool)Program.Field(panels, "_historyPending"), "A history update retains the open inspection and pending attention");
                dialog.Close();
                Wait(() => (bool)Program.Field(panels, "_historyPending") == false, "Closing inspection reveals and acknowledges the pending history update");

                JsonElement Storage(string request, bool ack = false)
                {
                    var reply = Evaluate(core, "await window.gameStudioDesktop.request('engine'," + JsonSerializer.Serialize(new
                    {
                        command = "storage", projectName = "Fixture", json = request, ack
                    }) + ")");

                    Check(reply.GetProperty("ok").GetBoolean(), "The scoped native storage transport completes");
                    using var document = JsonDocument.Parse(reply.GetProperty("value").GetString()!);

                    return document.RootElement.Clone();
                }

                probe = Evaluate(core, "await window.gameStudioDesktop.request('write',{path:'game.html',projectName:'Fixture',content:'corrupt'})");
                Check(probe.GetProperty("ok").GetBoolean() == false, "Hosted generic file writes cannot bypass ProjectEngine");

                var traces = Directory.EnumerateFiles(Path.Combine(root, "Workspace", "logs")).Select(File.ReadAllText)
                    .Where(text => text.Contains("Category: project-engine", StringComparison.Ordinal)).ToArray();

                Check(traces.Length > 0 && traces.Any(text => text.Contains("duration=", StringComparison.Ordinal))
                    && traces.All(text => text.Contains("native-private-save", StringComparison.Ordinal) == false),
                    "Engine operations retain bounded stage/timing diagnostics without SDK payloads");
                Ready(browser);
                var cardsBeforeFailedRename = ((IDictionary)Program.Field(history, "_cards")).Count;
                var beforeFailedRename = Property(files, "Engine");
                var rejectedRename = (Task)Call(browser, "RenameProjectAsync", "Second")!;

                try { Program.Pump(rejectedRename, 30); }
                catch (Exception) when (rejectedRename.IsFaulted) { }
                Check(rejectedRename.IsFaulted && (string)Property(project, "Name") == "Fixture",
                    "A colliding native rename fails without changing the current game name");
                var afterFailedRename = Property(files, "Engine");
                Check(ReferenceEquals(beforeFailedRename, afterFailedRename) == false
                    && ReferenceEquals(afterFailedRename, Program.Field(project, "_boundEngine")),
                    "A failed admitted rename reopens and rebinds the original engine rather than leaving stale UI subscriptions");
                var repairProbe = "*** Begin Patch\n*** Add File: agents_docs/after-failed-rename.md\n+Still bound to the correct game\n*** End Patch";
                Program.Pump((Task<string>)Call(browser, "ApplyDiffAsync", "diff-after-failed-rename", repairProbe, "Fixture")!, 30);
                Ready(browser);
                Check(((IDictionary)Program.Field(history, "_cards")).Count == cardsBeforeFailedRename + 1
                    && ((IDictionary)Program.Field(history, "_cards")).Contains("diff-after-failed-rename.xml"),
                    "History continues receiving commits from the reopened engine after failed rename");
                Click(panels, "ProjectPanel-History");
                Check(Evaluate(core, "!document.querySelector('#projectTabs,#newGameBtn,#loadProjectBtn,#projectMenu,#newGameDialog')").GetBoolean(),
                    "The actual native wrapper has no duplicate HTML game navigation");
                var originalGameBytes = File.ReadAllBytes(Path.Combine(root, "Workspace", "games", "Fixture", "game.html"));
                Evaluate(core, "(document.getElementById('gameMuteBtn').click(),true)");
                Wait(() => (bool)Program.Field(browser, "_muted") == false, "The game mute control changes only its owned native browser");
                Check((bool)Program.Field(Property(other, "Browser"), "_muted"), "Another game's audio preference is not changed");
                Evaluate(core, "(()=>{const s=document.getElementById('gameVolume');s.dispatchEvent(new KeyboardEvent('keydown',{key:'Home'}));for(let i=0;i<7;i++)s.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowRight'}));return true})()");
                Wait(() => Math.Abs((double)Program.Field(browser, "_gameVolume") - .35) < .001,
                    "The game volume reaches the scoped native state without a page reload");
                Call(browser, "SetMuted", true);
                Wait(() => Evaluate(core, "document.getElementById('gameMuteBtn').getAttribute('aria-pressed')==='true'").GetBoolean(),
                    "Global audio changes also update the game's mute control");
                Evaluate(core, "(document.getElementById('publishedModeBtn').click(),true)");
                Wait(() => Evaluate(core, "document.getElementById('gameModeStatus').textContent==='Playing the game'").GetBoolean(),
                    "Published mode is confirmed before game-only reload");
                var beforeGameReload = reloads;
                Evaluate(core, "(document.getElementById('gameReloadBtn').click(),true)");
                Wait(() => reloads == beforeGameReload + 1, "Reload game replaces only the game frame once");
                Wait(() => Evaluate(core, "document.getElementById('gameModeStatus').textContent==='Playing the game'").GetBoolean(),
                    "Game-only reload preserves the confirmed Published mode");
                Evaluate(core, "(document.getElementById('editorModeBtn').click(),true)");
                Ready(browser);
                Check(originalGameBytes.SequenceEqual(File.ReadAllBytes(Path.Combine(root, "Workspace", "games", "Fixture", "game.html"))), "Runtime controls and their audio adapter never rewrite saved game.html");
                var preservedController = Program.Field(browser, "_controller");
                var beforeDockReloads = reloads;
                var historyPage = Property(history, "Page");
                var horizontalViewer = (ScrollViewer)Property(Property(historyPage, "Scroller"), "Viewer");
                horizontalViewer.Offset = new Vector(3 * 232 + 20, 0);
                Program.Pump(Task.Delay(80));
                var beforeDockWidth = ((Control)Property(project, "GameFrame")).Bounds.Width;
                Click(panels, "ProjectPanelsDock");
                Program.Pump(Task.Delay(180));
                var sidePanels = (Grid)Program.Field(window, "_sidePanels");
                var verticalViewer = (ScrollViewer)Program.Field(historyPage, "_vertical");
                var historyItems = (StackPanel)Program.Field(history, "_items");
                Check((bool)Program.Field(window, "_panelsDocked") && ReferenceEquals(panels.Parent, sidePanels)
                    && historyItems.Orientation == Avalonia.Layout.Orientation.Vertical && sidePanels.Bounds.Height > window.ClientSize.Height * 0.7,
                    "Chevron moves the retained tabs to a full-height right-side view with vertical History cards");
                Check(verticalViewer.Offset.Y >= historyItems.Children[3].Bounds.Y - 2
                    && verticalViewer.Offset.Y < historyItems.Children[4].Bounds.Y,
                    "Horizontal-to-vertical switching preserves the nearest visible History card");
                Check(Grid.GetRowSpan((Control)Property(project, "GameFrame")) == 3
                    && ReferenceEquals(preservedController, Program.Field(browser, "_controller")) && reloads == beforeDockReloads,
                    "Docking gives the bottom space to the same live game without reloading it");
                using (var dockImage = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height)))
                {
                    dockImage.Render(window);
                    dockImage.Save(Path.Combine(AppContext.BaseDirectory, "native-panels-right.png"));
                }
                Check(TopLevel.GetTopLevel(sidePanels) == window && Math.Abs(((Control)Property(project, "GameFrame")).Bounds.Width - beforeDockWidth) <= 1,
                    "The in-window panel covers game tabs without shrinking the game or creating a popup");
                var wideWidth = window.Width;
                window.Width = 1000;
                Program.Pump(Task.Delay(100));
                Check(sidePanels.PointToScreen(new Point(sidePanels.Bounds.Width, 0)).X <= window.PointToScreen(new Point(window.ClientSize.Width, 0)).X + 1,
                    "The third column remains within the app at its minimum window width");
                window.Width = wideWidth;
                Program.Pump(Task.Delay(80));
                Evaluate(core, "(document.getElementById('gameFullscreenBtn').click(),true)");
                Wait(() => (bool)Property(Program.Field(window, "_fullscreen"), "IsActive"), "The HTML game fullscreen button invokes native game-only fullscreen");
                Check(sidePanels.IsVisible == false, "Game fullscreen hides the third-column panels");
                Check((double)Program.Field(browser, "_bottomCornerRadius") == 0 && FrameGeometryChecks.HasBottomMask(browser) == false,
                    "Game fullscreen removes the native viewport corner mask");
                Call(window, "SetGameFullscreen", false);
                Check(sidePanels.IsVisible, "Leaving fullscreen restores the right-docked panels");
                Check(FrameGeometryChecks.HasBottomMask(browser), "Leaving fullscreen restores the bottom-only native mask");
                Call(activities, "Begin", "dock-preview", "Offline", "Fixture", "A vertical activity card with its own message body.");
                Program.Pump(Task.Delay(80));
                var activityItems = (StackPanel)Program.Field(Property(project, "ActivityPane"), "_items");
                Check(activityItems.Orientation == Avalonia.Layout.Orientation.Vertical
                    && activityItems.Children.Count == 1 && activityItems.Children[0].Bounds.Width < sidePanels.Bounds.Width,
                    "Activities use vertical cards within the same side column");
                Call(activities, "Reset");
                Program.Pump((Task)Call(window, "ActivateGameAsync", other)!, 30);
                Check(panels.IsVisible == false && ((Control)Property(other, "Panels")).IsVisible,
                    "Docked panels stay scoped to the selected game");
                Program.Pump((Task)Call(window, "ActivateGameAsync", project)!, 30);
                Click(panels, "ProjectPanel-Activities");
                Click(panels, "ProjectPanelsDock");
                Program.Pump(Task.Delay(80));
                Click(panels, "ProjectPanel-History");
                Program.Pump(Task.Delay(180));
                Check((bool)Program.Field(window, "_panelsDocked") == false && ReferenceEquals(panels.Parent, Property(project, "Layout"))
                    && historyItems.Orientation == Avalonia.Layout.Orientation.Horizontal && horizontalViewer.Offset.X >= 3 * 232 - 2,
                    "Down chevron returns the retained tabs and scroll anchor to the bottom");
                Check(ReferenceEquals(preservedController, Program.Field(browser, "_controller")) && reloads == beforeDockReloads,
                    "Docking, fullscreen and game switching retain the original browser controller");
                Click(panels, "ProjectPanelsDock");
                Program.Pump(Task.Delay(80));
                var closingEngine = Property(files, "Engine");
                using var closingLease = (ProjectActivityLease)Call(closingEngine, "AdmitActivity")!;
                var closingGate = (System.Threading.SemaphoreSlim)Property(project, "ApplicationGate");
                Program.Pump(closingGate.WaitAsync());
                Task close;

                try
                {
                    // Keep the native command queued while close starts. The deliberate lease
                    // is not published to the UI, so engine admission must reject the command.
                    if (Button(history, "NativeHistoryUndo").IsEnabled == false)
                        Click(history, "HistoryPin-" + ((ProjectSession)Property(closingEngine, "Session")).ReadHistoryAsync().GetAwaiter().GetResult()[0].Name);
                    Click(history, "NativeHistoryUndo");
                    Confirm(true);
                    Check((bool)Property(project, "HistoryBusy"), "An admitted native history command retains its drain signal");
                    close = (Task)Call(window, "RemoveGameAsync", project)!;
                    Check(close.IsCompleted == false && Program.Field(browser, "_controller") != null,
                        "Closing waits for the queued history command without destroying its browser");
                }
                finally
                {
                    closingGate.Release();
                }
                Program.Pump(close, 60);
                Check(((Task)Property(project, "HistoryCompletion")).IsCompletedSuccessfully,
                    "A rejected history command completes its close drain successfully");
                Check(((TextBlock)Program.Field(history, "_notice")).Text?.Contains("activit", StringComparison.OrdinalIgnoreCase) == true,
                    "The rejected history outcome remains visible rather than being swallowed by cleanup");
                Check(((IList)Program.Field(window, "_projects")).Contains(project) == false,
                    "A history rejection does not prevent removing the game tab");
                Check(sidePanels.Children.Contains(panels) == false, "Closing a right-docked game removes its retained panel from the side host");
            }
            finally
            {
                window.Close();
                Wait(() => (bool)Program.Field(window, "_closeReady"), "Native project sessions drain before shutdown", 60);
            }
        }

        private static void Ready(object browser)
        {
            Wait(() =>
            {
                var controller = Program.Field(browser, "_controller") as CoreWebView2Controller;
                if (controller == null)
                    return false;
                var read = controller.CoreWebView2.ExecuteScriptAsync("!!window.gameStudioShell?.currentProject() && document.getElementById('gameModeStatus')?.textContent==='Authoring tools enabled'");
                Program.Pump(read, 10);

                return read.Result == "true";
            }, "The actual hosted game completes storage and mode readiness", 60);
        }

        private static void CheckExplorerPacket(CoreWebView2 core, object files, string root)
        {
            var capture = Task.Run(() => (SourceExportDto)Call(files, "CaptureExportSnapshot")!);
            Program.Pump(capture, 30);
            var export = capture.Result;
            using var transfer = (IDisposable)Program.Create("ProjectTransfer", root, root);
            foreach (var format in new[] { "aider", "v4a", "aider-explicit" })
            {
                var preview = Evaluate(core, $$"""
                    (() => {
                        $('source-format').value='{{format}}';
                        if ($('composer').inert) $('edit-prompt').click();
                        document.querySelector('#post-modes [data-mode=change]').click();
                        return [state.exampleId, exampleUpload.slice(0,12), $('example-task').value,
                            ...Array.from(explorer.pages.values()).filter(f=>f.section==='request').map(f=>f.text)];
                    })()
                    """);

                var prepare = Task.Run(() =>
                {
                    var corpus = export.Attachment(explicitLines: format == "aider-explicit").CopyBytes();

                    var packet = Call(transfer, "PrepareForFormat", corpus, null!, preview[2].GetString()!, "Fixture",
                        preview[0].GetString()!, format, null!, null!, null!, null!, export.Inventory)!;

                    var paths = ((System.Collections.Generic.IEnumerable<string>)Property(packet, "Files")).ToArray();
                    var upload = Path.GetFileNameWithoutExtension(paths[0]).Substring("instruction-".Length);
                    string Expected(int index)
                        => preview[index].GetString()!.Replace(preview[1].GetString()!, upload, StringComparison.Ordinal);

                    return paths.Length == 2 && Expected(3) == (string)Property(packet, "LaunchMessage")
                        && File.ReadAllBytes(paths[0]).SequenceEqual(System.Text.Encoding.UTF8.GetBytes(Expected(4)))
                        && File.ReadAllBytes(paths[1]).SequenceEqual(System.Text.Encoding.UTF8.GetBytes(Expected(5)));
                });

                Program.Pump(prepare, 30);
                Check(prepare.Result, "Explorer matches native chat and both prepared files for " + format);
            }
        }

        internal static void CheckTemplateExplorer(Window window)
        {
            var menu = Button(window, "StudioMenu");
            var flyout = (Flyout)menu.Flyout!;
            flyout.ShowAt(menu);
            Program.Pump(Task.Delay(150));
            Click((Control)flyout.Content!, "StudioMenuExplorer");
            Wait(() => window.OwnedWindows.Any(), "Explorer opens without a game");
            var overlay = window.OwnedWindows.Single();
            Control? Browser()
                => overlay.GetVisualDescendants().OfType<Control>().FirstOrDefault(item => item.GetType().Name == "BrowserView");

            Wait(() => Browser() != null, "Explorer creates the template browser");
            var browser = Browser()!;
            Program.Pump((Task)Property(browser, "WhenInitialized"), 30);
            var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
            Wait(() => Evaluate(core, "document.querySelector('#starter-preview')?.checkVisibility({visibilityProperty:true}) === true"
                + " && document.querySelector('#content').clientWidth > 0 && document.querySelector('.manifest-index').clientHeight > 0"
                + " && !document.documentElement.hasAttribute('data-starting') && document.querySelector('#explorer-loading').hidden").GetBoolean(),
                "Explorer displays the game template without games or demos");
            overlay.Close();
            Wait(() => !overlay.IsVisible, "Template Explorer closes");
        }

        private static void CheckExplorer(Window window, object files, string root)
        {
            var menu = Button(window, "StudioMenu");
            var flyout = (Flyout)menu.Flyout!;
            flyout.ShowAt(menu);
            Program.Pump(Task.Delay(150));
            var commands = (Control)flyout.Content!;
            var explorer = Button(commands, "StudioMenuExplorer");
            var workspace = Button(commands, "StudioMenuWorkspace");
            Check(explorer.Bounds.Width == workspace.Bounds.Width && explorer.Bounds.Height == workspace.Bounds.Height
                && explorer.HorizontalContentAlignment == Avalonia.Layout.HorizontalAlignment.Left
                && workspace.HorizontalContentAlignment == explorer.HorizontalContentAlignment,
                "Studio menu commands share a left edge and size");

            Click(commands, "StudioMenuExplorer");
            Wait(() => window.OwnedWindows.Any(item => AutomationProperties.GetAutomationId(item) == "StudioExplorerDialog"),
                "Studio Explorer opens from the Studio menu");
            var overlay = window.OwnedWindows.Single(item => AutomationProperties.GetAutomationId(item) == "StudioExplorerDialog");
            Control? Browser()
                => overlay.GetVisualDescendants().OfType<Control>().FirstOrDefault(item => item.GetType().Name == "BrowserView");

            Wait(() => Browser() != null, "Explorer has a dedicated browser");
            var browser = Browser()!;
            Wait(() => browser.Bounds.Width > overlay.ClientSize.Width * 0.7 && browser.Bounds.Height > overlay.ClientSize.Height * 0.6,
                "Explorer fills the available window instead of collapsing into a confirmation card");
            Program.Pump((Task)Property(browser, "WhenInitialized"), 30);
            var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
            Wait(() => Evaluate(core, "!!document.body?.classList.contains('exploring')").GetBoolean(), "Explorer reads the saved game");
            Check(Evaluate(core, "!document.getElementById('connect-start').getClientRects().length && !window.gameStudioShell").GetBoolean(),
                "Explorer needs no folder permission or running game");
            Check(overlay.Title?.Contains("Studio Explorer", StringComparison.OrdinalIgnoreCase) == true
                && Evaluate(core, "!/studio explorer/i.test(document.querySelector('.topbar').innerText)").GetBoolean(),
                "The native window supplies the only Studio Explorer heading");

            Evaluate(core, "(document.querySelector('#nav [data-document=\"project-manifest.json\"]').click(), true)");

            Wait(() => Evaluate(core, "CSS.highlights.get('source-property')?.size > 0").GetBoolean(),
                "Explorer highlights JSON keys in the embedded offline viewer");

            Check(Evaluate(core, """
                (() => {
                    const text = document.querySelector('#content pre.raw').textContent;
                    document.getElementById('raw-mode').click();
                    const literal = document.querySelector('#content pre.raw').textContent;
                    const clean = !CSS.highlights.has('source-property');
                    document.getElementById('read-mode').click();
                    document.querySelector('.overview-tab').click();

                    return clean && text === literal && JSON.parse(text).files !== undefined;
                })()
                """).GetBoolean(), "Read and Raw preserve the same manifest text");

            Check(Evaluate(core, """
                (async () => {
                    await $('request').onclick();
                    const editor = $('example-task');
                    editor.value = 'Add a second jump.';
                    editor.dispatchEvent(new Event('input'));
                    return editor.getClientRects().length > 0 && !$('composer').inert
                        && !document.querySelector('[data-document="@request/02-instruction.txt"]')
                        && !!document.querySelector('.agent-hint');
                })()
                """).GetBoolean(), "Prompt starts with an editable draft and waits for an explicit preview");
            Check(Evaluate(core, """
                (() => {
                    // An empty inline block sits on the actual text baseline.
                    function baseline(selector) {
                        const parent = document.querySelector(selector);
                        const node = [...parent.childNodes].find(n => n.nodeType === 3 && n.data.trim());
                        const label = document.createElement('bdi');
                        const marker = document.createElement('i');
                        marker.style.cssText = 'display:inline-block;vertical-align:baseline;width:0;height:0';
                        node.replaceWith(label);
                        label.append(node, marker);
                        try { return marker.getBoundingClientRect().top; }
                        finally { label.replaceWith(node); }
                    }
                    const aligned = (a, b) => Math.abs(baseline(a) - baseline(b)) < 0.5;
                    const center = selector => {
                        const box = document.querySelector(selector).getBoundingClientRect();
                        return box.top + box.height / 2;
                    };
                    const heading = document.querySelector('.agent-title');
                    const axis = heading.getBoundingClientRect().top + heading.clientTop + heading.clientHeight / 2;
                    return Math.abs(center('.agent-title > svg') - axis) < 0.5
                        && Math.abs(center('.prompt-heading > svg') - center('.prompt-project svg')) < 0.5
                        && aligned('.prompt-heading', '#prompt-game')
                        && aligned('#post-modes button span', '[data-mode=change] span')
                        && aligned('#add-snap', '.resource-choice > span')
                        && Math.abs(center('#add-snap svg') - center('.resource-choice svg')) < 0.5
                        && !document.querySelector('#scroll #toc');
                })()
                """).GetBoolean(), "Explorer shares Prompt baselines and keeps the index outside the document scroller");
            CheckExplorerPacket(core, files, root);
            Check(Evaluate(core, "!document.querySelector('#part-size, #part-number, #sim-parts')").GetBoolean(),
                "Explorer always previews a single project file");
            Check(Evaluate(core, "document.querySelectorAll('#nav .file-stats').length>=3 && !document.querySelector('#sim-panel input[type=file]')").GetBoolean(),
                "Simulations show text sizes and line counts without requesting local attachments");
            Check(Evaluate(core, """
                (() => {
                    const previous = state.exampleId;
                    $('edit-prompt').click();
                    const editor = $('example-task');
                    if (editor.value !== 'Add a second jump.' || $('composer').inert) return false;
                    editor.value = 'Add a third jump.';
                    editor.dispatchEvent(new Event('input'));
                    $('add-snap').click();
                    document.querySelector('#post-modes [data-mode=change]').click();
                    const preview = $('content').textContent;
                    return $('composer').inert && state.exampleId !== previous && preview.includes(state.exampleId)
                        && preview.includes(editor.value) && !!document.querySelector('.colour-screenshot[data-colour]')
                        && !document.querySelector('#example-routing-id, #randomise-routing-id, #agent-preset');
                })()
                """).GetBoolean(), "Editing preserves the draft and regenerates the preview with a fresh ID and highlighted snap");
            Check(Evaluate(core, "document.getElementById('raw-mode').getClientRects().length > 0").GetBoolean(),
                "A draft snap leaves the document toolbar visible");
            Check(Evaluate(core, "document.getElementById('content').textContent.includes('screenshot-') && !document.getElementById('compare')").GetBoolean(),
                "The live chat shows the snap filename without a separate comparison");
            Check(Evaluate(core, "(document.getElementById('area-project').click(),document.querySelector('#nav .studio-file .file-stats').textContent.includes('line'))").GetBoolean(),
                "Source file rows show line counts");
            Check(Evaluate(core, """
                (async () => {
                    const pin = document.querySelector('#open-tabs .pin-tab');
                    if (!pin) return false;
                    pin.click();
                    const manifest = document.querySelector('#nav .studio-file[data-document="project-manifest.json"]');
                    const bridge = document.querySelector('#nav .studio-file[data-document="host/bridge.js"]');
                    const shell = document.querySelector('#nav [data-document="host/shell.html"]');
                    if (!shell || shell.closest('details') !== bridge?.closest('details')) return false;
                    if (!manifest || !bridge || document.querySelector('#wrapper, #browse')) return false;
                    manifest.click();
                    if (!document.querySelector('#metadata .file-fact')) return false;
                    await document.getElementById('request').onclick();
                    return !!document.querySelector('[data-document=\"@request/02-instruction.txt\"]')
                        && document.querySelectorAll('#open-tabs > div').length === 2
                        && document.querySelectorAll('#open-tabs .pinned').length === 1;
                })()
                """).GetBoolean(), "Studio files and game source share one tree and preserve pinned tabs");
            Check(Evaluate(core, """
                (() => {
                    if ($('composer').inert) $('edit-prompt').click();
                    $('add-snap').click();
                    $('add-game').click();
                    document.querySelector('#post-modes [data-mode=prompt]').click();
                    return document.querySelectorAll('#draft-strip .snap-tile').length === 2
                        && document.querySelectorAll('#draft-strip .game-tile').length === 1
                        && !document.querySelector('#request-kind option[value=resource]');
                })()
                """).GetBoolean(), "Ask agent supports Game and multiple snaps without a Resource request");
            Check(overlay.CanResize && overlay.SystemDecorations == SystemDecorations.Full,
                "Explorer is a resizable window with native window controls");
            Check(overlay.WindowState == WindowState.Normal
                && Math.Abs(overlay.ClientSize.Width - Math.Max(overlay.MinWidth, window.ClientSize.Width - 80)) < 3
                && Math.Abs(overlay.ClientSize.Height - Math.Max(overlay.MinHeight, window.ClientSize.Height - 80)) < 3,
                "Explorer opens inset from Studio");
            overlay.Width = 850;
            overlay.Height = 600;
            Wait(() => Math.Abs(browser.Bounds.Width - 850) < 3 && Math.Abs(browser.Bounds.Height - 600) < 3,
                "Explorer fills the resized client area");
            Check(Evaluate(core, """
                (() => {
                    document.getElementById('reference').click();
                    document.getElementById('diagnostics').click();
                    return document.body.classList.contains('diagnosing');
                })()
                """).GetBoolean(), "Explorer opens Diagnostics independently of Reference");
            Evaluate(core, "(document.getElementById('area-project').click(),true)");
            foreach (var name in new[] { "Second", "Example", "Game template", "Fixture" })
            {
                var target = JsonSerializer.Serialize(name);
                Evaluate(core, $$"""
                    (() => {
                        document.getElementById('project').click();
                        const items = document.querySelectorAll('#project-picker .project-row');
                        const row = Array.from(items).find(item => item.querySelector('strong').textContent === {{target}});
                        row.click();

                        return true;
                    })()
                    """);
                Wait(() => Evaluate(core, $"document.getElementById('project').dataset.activeName === {target}").GetBoolean(),
                    "Explorer selects " + name);
                if (name == "Game template")
                {
                    Evaluate(core, "(document.querySelector('.overview-tab').click(),true)");
                    Wait(() => Evaluate(core, "!!document.querySelector('.overview-links #starter-preview')").GetBoolean(),
                        "The starter overview offers a preview");

                    Check(Evaluate(core, """
                        new Promise(resolve => {
                            const timer = setTimeout(() => resolve(false), 10000);
                            window.addEventListener('message', function ready(event) {
                                if (event.source !== document.querySelector('.template-frame')?.contentWindow) return;
                                const reply = JSON.parse(event.data);
                                if (reply.channel !== 'gamestudio.lifecycle/v1' || reply.action !== 'ready') return;
                                window.removeEventListener('message', ready);
                                clearTimeout(timer);
                                resolve(activePreview?.lifecycle.state.ready
                                    && activePreview.modes.snapshot.mode === 'published'
                                    && !activePreview.session.status.canSave
                                    && !document.querySelector('.doc-actions').getClientRects().length);
                            });
                            document.querySelector('.overview-links #starter-preview').click();
                        })
                        """).GetBoolean(), "The isolated starter preview acknowledges readiness in Published mode without saving");
                }
            }

            Check(Evaluate(core, """
                (async () => {
                    const click = id => document.getElementById(id).click();
                    await document.getElementById('request').onclick();
                    document.querySelector('[data-mode="change"]').click();
                    document.querySelector('[data-document="@request/02-instruction.txt"]').click();
                    const rendered = document.querySelector('#content h1') && document.querySelector('#toc a')
                        && document.querySelector('#content .colour-format');
                    click('raw-mode');
                    return !!rendered && document.querySelector('#content pre.raw').textContent.startsWith('# ');
                })()
                """).GetBoolean(), "Simulation renders indexed, highlighted instructions and retains the literal source");
            Check(Evaluate(core, "!document.getElementById('close-explorer')").GetBoolean(),
                "Explorer has no duplicate in-page close button");
            overlay.Close();
            Wait(() => !overlay.IsVisible, "Explorer closes");
        }

        private static JsonElement Evaluate(CoreWebView2 core, string expression)
        {
            var run = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
            {
                expression = "(async()=>{" + "return " + expression + ";})()", awaitPromise = true, returnByValue = true
            }));

            Program.Pump(run, 30);
            using var document = JsonDocument.Parse(run.Result);

            if (document.RootElement.TryGetProperty("exceptionDetails", out var exception))
            {
                var reason = exception.TryGetProperty("exception", out var error)
                    && error.TryGetProperty("description", out var description)
                    ? description.GetString()
                    : exception.GetProperty("text").GetString();

                throw new InvalidOperationException("Browser verification failed. " + reason);
            }

            return document.RootElement.GetProperty("result").GetProperty("value").Clone();
        }

        private static void Wait(Func<bool> predicate, string message, int seconds = 30)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (predicate() == false && DateTime.UtcNow < until)
                Program.Pump(Task.Delay(20));
            Check(predicate(), message);
        }

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object? Call(object owner, string method, params object[] arguments)
            => owner.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(owner, arguments);

        private static Button Button(Control owner, string id)
            => owner.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == id);

        private static void Click(Control owner, string id)
            => Button(owner, id).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
