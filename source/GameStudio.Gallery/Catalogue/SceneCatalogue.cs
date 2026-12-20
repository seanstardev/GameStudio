using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GameStudio.App;
using GameStudio.Engine;
using static GameStudio.Gallery.ControlExamples;

namespace GameStudio.Gallery
{
    /// <summary>Registers the Gallery samples with their source controls and preview dimensions.</summary>
    internal static class SceneCatalogue
    {
        public static IReadOnlyList<GalleryScene> Build()
        {
            var scenes = new List<GalleryScene>();
            void Add(string group, string name, int width, int height, string source, Func<Control> create)
                => scenes.Add(new GalleryScene(group, name, width, height, source, create));

            void Dialog(string group, string name, string source, Func<Window, Task> open, int width = 880, int height = 600)
                => scenes.Add(new GalleryScene(group, name, width, height, source, () => Workspace(false), open));

            Add("Workspace", "Compact layout", 900, 620, "ProjectPanelsView", () => Workspace(false));
            Add("Workspace", "Narrow split", 780, 560, "ProjectPanelsView", () => Workspace(true));
            Add("Workspace", "New game", 980, 650, "NewGameCreationView", NewGame);
            Add("Workspace", "Choose a game", 720, 450, "OpenGameListView", () =>
                new OpenGameListView(Projects, new Dictionary<string, Bitmap>(), new[] { Games[1] }));
            Add("Workspace", "Loading library", 640, 360, "LandingPageView", () =>
            {
                var view = new LandingPageView();
                view.Loading();

                return view;
            });
            Add("Workspace", "Library unavailable", 640, 360, "LandingPageView", () =>
            {
                var view = new LandingPageView();
                view.Failed("The game folder is unavailable. Reconnect the drive and try again.");

                return view;
            });

            foreach (var width in new[] { 620, 440, 820 })
                Add("Prompt", "Draft · " + width, width, 320, "PromptWorkspaceView", () => Prompt("Draft"));
            foreach (var example in new[] { "Attachments", "Missing attachment" })
                Add("Prompt", example, 940, 280, "PromptWorkspaceView", () => Prompt(example));

            foreach (var state in new[] { "Create game", "Empty", "Long draft", "Advisory", "Uploading" })
                Add("Prompt", state, 550, 275, "PostingBarView", () => Prompt(state));
            Add("Prompt", "Phrase book", 480, 285, "PhraseBookView", () =>
            {
                var book = new PhraseBookView();
                book.Present(new[] { new PhraseEntryDto("a", Brief, true), new PhraseEntryDto("b", "Preserve the existing controls.", false) });

                return book;
            });
            Dialog("Agents", "Manage agents", "AgentManagerView", OverlayExamples.AgentsAsync, 1080, 680);
            Dialog("Messages", "Applying changes", "ApplicationBusyView", OverlayExamples.BusyAsync);
            Dialog("Resources", "Incoming text", "ResourcePreviewView", OverlayExamples.CaptureAsync, 980, 630);
            Dialog("Resources", "Snapshot preview", "SnapshotPreviewView", OverlayExamples.SnapAsync);
            foreach (var mode in CheckpointReviewView.Modes)
                Add("Checkpoints", mode, 940, 584, "CheckpointTransitionView", () => new CheckpointReviewView(mode));

            Dialog("Checkpoints", "Saved milestones", "CheckpointsView", OverlayExamples.CheckpointsAsync, 970, 625);
            Add("Agents", "Agent strip", 520, 110, "AgentButtonStripView", AgentStrip);
            Add("Checkpoints", "Transition", 500, 290, "CheckpointTransitionView", OverlayExamples.Transition);
            Add("Agents", "Agent settings", 1060, 680, "AgentManagerView", () => AgentSettings(false));
            Add("Agents", "Settings · narrow", 720, 560, "AgentManagerView", () => AgentSettings(false));
            Add("Agents", "Settings · error", 940, 640, "AgentManagerView", () => AgentSettings(true));
            Add("Agents", "Integration formats", 520, 230, "AgentDiffFormatView", () => new AgentDiffFormatView());
            Add("Agents", "Profile tooltip", 390, 240, "AgentToolTipView", () =>
                Row(new AgentToolTipView(Agents[0], StudioIcons.Create(StudioIcons.Agent, Brushes.White))));
            Add("Activity", "Correction actions", 810, 400, "ActivityFailureView", () => new CorrectionReviewView());
            foreach (var state in new[] { "Waiting", "Faults", "Empty" })
            {
                Add("Activity", state + " · bottom", 810, 260, "ProjectPanelsView", () => Board(state, false));
                Add("Activity", state + " · side", 320, 580, "ProjectPanelsView", () => Board(state, true));
            }
            foreach (var phase in new[] { "waiting", "rejected", "ready", "blocked", "processing", "failed" })
                Add("Activity", "Card · " + phase, 340, 215, "ActivityCardView", () =>
                {
                    var card = new ActivityCardView("game", Activity(phase), ActivityPresentationEnum.Board);
                    card.SetActive(true);
                    card.DetachedFromVisualTree += (_, _) => card.Dispose();

                    return Row(card);
                });
            Add("History", "Applied and undone", 820, 212, "HistoryView", () => ControlExamples.History(false, false));
            Add("History", "Side dock", 310, 540, "HistoryView", () => ControlExamples.History(true, false));
            Add("History", "No changes", 500, 208, "HistoryView", () => ControlExamples.History(false, true));
            Add("History", "Patch contents", 680, 330, "PatchCodeView", () =>
                new PatchCodeView(new[] { new PatchFileDto("game/harbour.js", new[] { new PatchLineDto("const glow = 0.24", "remove"),
                    new PatchLineDto("const glow = 0.82", "add"), new PatchLineDto("drawLights(glow)", "context") }) }));
            Add("Resources", "Library · bottom", 830, 210, "ResourcePageView", () => ResourceList(false));
            Add("Resources", "Library · side", 312, 530, "ResourcePageView", () => ResourceList(true));
            Add("Resources", "Long story", 540, 372, "ResourceTextEditorView", () => new ResourceTextEditorView(LongText, true));
            Dialog("Resources", "Markdown · preview and edit", "ResourceMarkdownView", owner =>
                ResourcePreviewView.ShowSavedAsync(owner, Resources[1], Agents[0], Resources.Select(x => x.Name).ToArray(), false, Library), 1080, 710);
            Add("Resources", "File types", 700, 406, "ResourceCardView", Cards);
            Dialog("Resources", "Saved text · overlay", "ResourcePreviewView", owner =>
                ResourcePreviewView.ShowSavedAsync(owner, Resources[0], Agents[0], Resources.Select(x => x.Name).ToArray(), false, Library), 990, 620);
            foreach (var action in new[] { ResourcePreviewOutcomeEnum.RenameRequested, ResourcePreviewOutcomeEnum.DeleteRequested })
                Dialog("Resources", action == ResourcePreviewOutcomeEnum.DeleteRequested
                    ? "Delete resource"
                    : "Rename resource",
                    "ResourceActionDialog", owner => ResourceActionDialog.ShowOwnedAsync(owner, action, "Harbour story", new[] { "Harbour story", "Lighting plan" }));

            Dialog("Overlays", "Game settings", "GameWorkspaceDialogs", owner => GameWorkspaceDialogs.SettingsAsync(owner, Games[0],
                _ => Task.CompletedTask, () => Task.FromResult("Gallery preview"), () => Task.FromResult(false), null));
            Dialog("Overlays", "Open game", "GameWorkspaceDialogs", owner => GameWorkspaceDialogs.OpenAsync(owner, Projects, _ => Task.CompletedTask, Array.Empty<string>()));
            Dialog("Overlays", "New game", "GameWorkspaceDialogs", owner => GameWorkspaceDialogs.NewWithSourcesAsync(owner, _ => Task.CompletedTask, Projects, Resources), 1040, 690);
            Dialog("Overlays", "Delete game", "GameDeleteDialog", owner => GameDeleteDialog.ShowAsync(owner,
                new ProjectDeletionInfoDto(Games[0], "fixture", 4, true, true, true, true), _ => Task.CompletedTask, _ => Task.CompletedTask));
            Dialog("Overlays", "Close Studio", "ApplicationCloseDialog", owner => ApplicationCloseDialog.ShowAsync(owner, 3));
            Dialog("Overlays", "Close game", "ProjectCloseDialog", owner => ProjectCloseDialog.ShowAsync(owner, Games[2]));
            Dialog("Overlays", "Remove agent", "AgentRemoveDialog", owner => new AgentRemoveDialog("Atlas").ShowOwnedAsync(owner));
            Dialog("Overlays", "Active requests", "AgentActivitiesDialog", owner => new AgentActivitiesDialog("Atlas and Nora", 3, 1).ShowOwnedAsync(owner));
            CardOverlayCatalogue.Register(scenes, () => Workspace(false));
            foreach (var permanent in new[] { false, true })
                Dialog("Checkpoints", permanent
                    ? "Permanent deletion"
                    : "Delete checkpoint", "CheckpointDeleteView", owner =>
                    CheckpointDeleteView.ShowAsync(owner, Fixture<CheckpointInfoDto>("Checkpoint 04", 4L, Games[0], "Harbour lights", Brief,
                        DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 560000L, 420000L, 8, "fixture"), permanent));
            Dialog("Checkpoints", "New game from checkpoint", "GameWorkspaceDialogs", owner =>
                GameWorkspaceDialogs.NewFromCheckpointAsync(owner, (_, _) => Task.CompletedTask, "Harbour lights"));
            foreach (var state in Enum.GetValues<GamePreviewRecoveryEnum>())
                Add("Games", "Tabs · " + state, 650, 82, "GameTabsView", () => Tabs(state));
            Add("Messages", "Application error", 560, 125, "ErrorNoticeView", () =>
            {
                var view = new ErrorNoticeView();
                view.Show(Problem);

                return view;
            });
            foreach (var name in new[] { "Posting warning", "Click Send", "Uploading", "Loading preview" })
                Add("Messages", name, 540, 320, BrowserExamples.Source(name), () => BrowserExamples.Create(name));
            Add("Motion", "Busy indicators", 330, 120, "BusyIndicatorView", Spinner);
            Add("Motion", "Overlay spinner", 240, 150, "OverlaySpinnerView", () => Row(new OverlaySpinnerView()));
            Add("Motion", "Sleeping agent", 225, 80, "SleepIndicatorView", () =>
            {
                var sleep = new SleepIndicatorView();
                sleep.SetActive(true);

                return Row(sleep);
            });
            Add("Controls", "Theme picker", 350, 96, "ThemePickerView", () => Row(new ThemePickerView()));
            Add("Controls", "Starting point", 350, 96, "StartingPointBadgeView", () => Row(new StartingPointBadgeView()));
            foreach (var page in typeof(StudioIcons).GetFields().Where(field => field.IsLiteral && field.FieldType == typeof(string)).Chunk(10).Select((items, i) => (items, i)))
                Add("Icons", "SVG collection · " + (page.i + 1), 510, 490, "StudioIcons", () =>
                {
                    var rows = new StackPanel { Spacing = 8 };
                    foreach (var field in page.items)
                    {
                        var row = Row(new TextBlock { Width = 168, Text = field.Name, VerticalAlignment = VerticalAlignment.Center });
                        foreach (var size in new[] { 12, 16, 20, 24, 32, 40 })
                            row.Children.Add(StudioIcons.Create((string)field.GetRawConstantValue()!, StudioTheme.Brush("#B7C8DF"), size));
                        rows.Children.Add(row);
                    }

                    return rows;
                });

            return scenes;
        }

        private static Control Cards()
        {
            var panel = new WrapPanel();
            foreach (var resource in Resources)
            {
                var card = new ResourceCardView(resource, false, null) { Width = 216, Height = 180, Margin = new Thickness(4) };
                card.DetachedFromVisualTree += (_, _) => card.Dispose();
                panel.Children.Add(card);
            }

            return panel;
        }

        private static Control Workspace(bool narrow)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
            var left = new DockPanel();
            var right = new DockPanel();
            var agents = AgentStrip();
            DockPanel.SetDock(agents, Dock.Top);
            left.Children.Add(agents);
            var prompt = Prompt("Draft");
            prompt.Height = 320;
            DockPanel.SetDock(prompt, Dock.Bottom);
            left.Children.Add(prompt);
            left.Children.Add(BrowserExamples.Backdrop());
            var tabs = Tabs(GamePreviewRecoveryEnum.None);
            DockPanel.SetDock(tabs, Dock.Top);
            right.Children.Add(tabs);
            var panel = Board("Waiting", false);
            panel.Height = 250;
            DockPanel.SetDock(panel, Dock.Bottom);
            right.Children.Add(panel);
            right.Children.Add(new Border { Background = StudioTheme.Brush("#16283B"), Child = StudioBranding.CreateLogo(narrow
                ? 58
                : 82) });
            grid.Children.Add(left);
            var splitter = new StudioSplitterView(GridResizeDirection.Columns);
            Grid.SetColumn(splitter, 1);
            grid.Children.Add(splitter);
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);

            return grid;
        }
    }
}
