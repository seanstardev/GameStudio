using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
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
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class CheckpointViewChecks
    {
        private static readonly Assembly App = Assembly.Load("GameStudio.App");

        internal static void Run(bool threeDimensional = false, bool newGameOnly = false, string? sourceProjects = null, bool deletionOnly = false)
        {
            var gameName = threeDimensional
                ? "Castle Town"
                : "Willowmere";

            var root = Path.Combine(AppContext.BaseDirectory, Path.GetRandomFileName());
            if (deletionOnly && root.Length < 174)
                root = Path.Combine(root, new string('d', 174 - root.Length));
            if (threeDimensional)
                root = Path.Combine(root, new string('a', 100), new string('b', 100), "Deep game");


            FixtureFolders.Use(root);
            var folder = Path.Combine(root, "Workspace", "games", gameName);
            Directory.CreateDirectory(folder);

            var projects = sourceProjects
                ?? Path.Combine(FixtureFolders.Checkout, "source", "GameStudio.Content", "Workspace", "games");

            File.Copy(Path.Combine(projects, gameName, "game.html"), Path.Combine(folder, "game.html"));

            var opening = (Task)App.GetType("GameStudio.App.NativeProjectEngine")!.GetMethod("OpenAsync")!
                .Invoke(null, new object[] { root, gameName, System.Threading.CancellationToken.None })!;

            Program.Pump(opening, 60);
            var engine = opening.GetType().GetProperty("Result")!.GetValue(opening)!;
            var files = Program.Create("ProjectFilesProxy", root, true, gameName, true);
            Call(files, "AttachEngine", engine);
            var project = Program.Create("ProjectSessionView", files);
            var browser = Property(project, "Browser");
            using var modeChecks = new GameModeChecks(browser);
            var content = Program.Create("StudioContent", root);
            Call(browser, "EnableProjectBridge", files, content, Property(project, "ApplicationGate"));

            var layout = deletionOnly
                ? new Grid()
                : (Control)Property(project, "Layout");

            var owner = new Window { Width = 1520, Height = 960, Background = Brushes.Black, Content = layout, Title = "Checkpoint UI verification" };
            owner.Show();
            if (deletionOnly == false)
            {
                Call(browser, "SetProjectActive", true);
                Call(browser, "Navigate", Property(content, "IndexUri"));
                var initialized = (Task<bool>)Property(browser, "WhenInitialized");

                Program.Pump(initialized, 60);
                Check(initialized.Result, "WebView2 initialises before the game readiness check");
                Until(() => ((string)Program.Field(browser, "_gameStartupSession")).Length > 0
                    && (bool)Program.Field(browser, "_gameStartupPending") == false, 60);
            }
            if (deletionOnly == false)
            {
                var panels = (Control)Property(project, "Panels");
                panels.IsVisible = true;
                var historyPane = (Control)Property(project, "HistoryPane");
                var historyHeading = owner.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "ProjectPanel-History");
                historyHeading.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(60));
                var flag = owner.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "HistoryCheckpoints");
                var page = (Control)Property(historyPane, "Page");
                var flagBottom = flag.TranslatePoint(new Point(0, flag.Bounds.Height), page)!.Value.Y;
                Check(page.Bounds.Height - flagBottom >= 0 && page.Bounds.Height - flagBottom <= 24,
                    "Horizontal History anchors the Checkpoints flag at the bottom of its fixed command area");
                Call(panels, "SetVertical", true);
                Program.Pump(Task.Delay(60));
                var redo = owner.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NativeHistoryRedo");
                var redoBottom = redo.TranslatePoint(new Point(0, redo.Bounds.Height), page)!.Value.Y;
                var flagTop = flag.TranslatePoint(default, page)!.Value.Y;
                Check(flagTop > redoBottom && flagTop - redoBottom < 70, "Vertical History places the flag beneath Undo/Redo and its separator");
                Call(panels, "SetVertical", false);
                Program.Pump(Task.Delay(2000));
            }
            byte[] png;
            if (deletionOnly)
            {
                // Deletion tests never start gameplay. Generate a preview without reading personal captures.
                using var preview = new SkiaSharp.SKBitmap(320, 180);
                preview.Erase(SkiaSharp.SKColors.SteelBlue);
                using var encoded = preview.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                png = encoded.ToArray();
            }
            else
            {
                var capturing = (Task<byte[]>)Call(browser, "CaptureScreenshotAsync")!;
                Program.Pump(capturing);
                png = capturing.Result;
                CheckpointScreenChecks.Run(png, threeDimensional);
            }
            var store = new CheckpointStore(folder);
            var one = store.Create("alpha", "A first playable milestone. Village movement, interiors and world editing are ready to explore.", png, store.CaptureIdentity());
            var privateRecords = TestUserPlanner.Create(new FileProjectStorage(folder));
            Program.Pump(privateRecords.WriteAsync("user", "slot-1", "{\"level\":2}", null));
            var two = store.Create("beta", "Navigation and saved progress verified. Ready for a longer play session.", png, store.CaptureIdentity());
            var current = privateRecords.ReadAsync("user", "slot-1");
            Program.Pump(current);
            Program.Pump(privateRecords.WriteAsync("user", "slot-1", "{\"level\":3}", current.Result!.Revision));
            store.Create("release", "Stable preview build for review.", png, store.CaptureIdentity());

            var frozen = Directory.GetFiles(Path.Combine(folder, "checkpoint"), "*", SearchOption.AllDirectories)
                .ToDictionary(path => path, path => new { Hash = ContentIdentity.Hash(File.ReadAllBytes(path)), Modified = File.GetLastWriteTimeUtc(path) });

            var show = (Task)App.GetType("GameStudio.App.CheckpointsView")!.GetMethod("ShowAsync", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, new object[] { owner, project, content, (Func<bool>)(() => false) })!;

            Window? dialog = null;

            try
            {
                Until(() => owner.OwnedWindows.Any(window => window.Title == "Checkpoints"), 20);
                dialog = owner.OwnedWindows.Single(window => window.Title == "Checkpoints");
                Until(() => Find("Checkpoint-3") != null && Find("PlayCheckpoint") != null, 30);
                Check(Find("NewCheckpoint")!.IsEnabled == false, "Unchanged saved state disables creation while checkpoint browsing remains available");
                Check(dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Total diffs")
                    && dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Since checkpoint") == false,
                    "Checkpoint details show captured history without an obsolete post-checkpoint count");
                var navigation = Find("NewCheckpoint")!;
                var footer = (Grid)navigation.GetVisualParent()!;
                dialog.UpdateLayout();
                var play = Find("PlayCheckpoint")!;
                var restoreAction = Find("RestoreCheckpoint")!;
                var branch = Find("NewGameFromCheckpoint")!;
                var left = play.TranslatePoint(default, footer)!.Value;
                var middle = restoreAction.TranslatePoint(default, footer)!.Value;
                var right = branch.TranslatePoint(default, footer)!.Value;
                Check(new[] { play, restoreAction, branch }.All(button => button.Bounds.Width >= 92)
                    && Math.Abs(left.Y - middle.Y) <= 1 && Math.Abs(middle.Y - right.Y) <= 1
                    && left.X + play.Bounds.Width < middle.X && middle.X + restoreAction.Bounds.Width < right.X
                    && Math.Abs(footer.Bounds.Width - right.X - branch.Bounds.Width) <= 1,
                    "Checkpoint management actions fit on one line with the primary action at the right");
                var dividers = footer.Children.OfType<Border>().Where(item => item.Height == 1).ToArray();
                Check(dividers.Length == 2 && Math.Abs(dividers[0].Bounds.Y - dividers[1].Bounds.Y) < 0.1
                    && dividers[0].Bounds.Right < dividers[1].Bounds.Left
                    && Math.Abs(dividers[0].Bounds.Width - navigation.Bounds.Width) < 0.1,
                    "The footer has separate aligned rules matching its left and right columns");
                var title = dialog.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Checkpoint #3");

                var note = dialog.GetVisualDescendants().OfType<TextBlock>().Single(text =>
                    text.Text?.StartsWith("A checkpoint preserves", StringComparison.Ordinal) == true);

                var titleRow = title.GetVisualParent()!;
                var noteCentre = note.TranslatePoint(new Point(0, note.Bounds.Height / 2), dialog)!.Value.Y;
                var titleCentre = titleRow.TranslatePoint(new Point(0, titleRow.Bounds.Height / 2), dialog)!.Value.Y;
                Check(Math.Abs(noteCentre - titleCentre) <= 1,
                    "The checkpoint detail heading starts alongside the preservation note");
                var identity = ((Grid)title.GetVisualParent()!).Children.OfType<Grid>().Single();
                var titleName = identity.Children.OfType<TextBlock>().Single();
                var titlePill = identity.Children.OfType<Border>().Single();
                Check(titleName.Bounds.Right < titlePill.Bounds.Left
                    && Math.Abs(titlePill.Bounds.Right - identity.Bounds.Width) < 0.1,
                    "The checkpoint heading anchors its stage pill furthest right, after the captured game name");
                if (newGameOnly)
                {
                    CheckpointGameViewChecks.Exercise(dialog, (Task<string?>)show, folder, gameName, store.List().First());

                    return;
                }

                if (deletionOnly)
                {
                    var liveGame = File.ReadAllBytes(Path.Combine(folder, "game.html"));
                    var liveBase = File.ReadAllBytes(Path.Combine(folder, "state/base.html"));
                    var liveSession = Property(files, "Engine");
                    var survivor = store.DeletionIdentity(one.Folder);
                    ExerciseDeletionDialog(true, false);
                    ExerciseDeletionDialog(false, false);
                    ExerciseDeletionDialog(true, true);
                    ExerciseDeletionDialog(false, true);
                    Check(store.List().Count == 3, "Offering and confirming a permanent choice never deletes files by itself");
                    Click("DeleteCheckpoint-3");
                    Until(() => PromptReady("Delete checkpoint?"), 15);
                    var confirm = owner.OwnedWindows.Single(window => window.Title == "Delete checkpoint?");
                    var back = confirm.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "CheckpointDeleteBack");
                    Check(back.IsDefault && back.IsCancel, "Checkpoint deletion defaults to Back and supports Escape");
                    Check(confirm.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Inlines?.OfType<Run>().Any(run => run.Text?.Contains("#3", StringComparison.Ordinal) == true) == true),
                        "Deletion confirmation identifies the exact numbered checkpoint");
                    Check(ComposedAlignmentChecks.Audit(confirm, "checkpoint-delete-confirm") == 0,
                        "Actual checkpoint confirmation buttons have aligned painted icons and captions");
                    back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Until(() => Find("DeleteCheckpoint-3")?.IsEffectivelyEnabled == true && Find("PlayCheckpoint")?.IsEnabled == true, 20);
                    Check(store.List().Count == 3, "Back leaves every checkpoint intact");
                    Save("checkpoints-delete-cards.png");
                    Click("PlayCheckpoint");
                    Until(() => dialog.GetVisualDescendants().Any(item => item.GetType().Name == "BrowserView"), 30);
                    Click("DeleteCheckpoint-3");
                    Until(() => PromptReady("Delete checkpoint?"), 20);
                    Check(dialog.GetVisualDescendants().All(item => item.GetType().Name != "BrowserView"),
                        "Deleting while preview startup is pending cancels and removes that preview before confirmation");
                    // Force the main window's busy refresh after confirmation, before the file call.
                    var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    project.GetType().GetProperty("SettingsCompletion")!.SetValue(project, pending.Task);
                    ConfirmRecycle();

                    try
                    {
                        Until(() => (bool)Property(project, "HistoryBusy"), 15);
                        Call(project, "UpdateFileBusy", true, false);
                        var blocked = false;

                        try
                        {
                            Call(files, "DeleteCheckpoint", one.Folder, "invalid-test-identity", false);
                        }
                        catch (TargetInvocationException error) when (error.InnerException is InvalidOperationException failure
                            && failure.Message == "Finish this game's work before deleting a checkpoint.")
                        {
                            blocked = true;
                        }
                        Check(blocked, "A concurrent handoff still blocks checkpoint deletion");
                        var locked = (bool)Call(project, "UpdateFileBusy", false, false)!;
                        Check(locked, "The shell remains locked for the confirmed deletion");
                        Program.Pump((Task)Call(browser, "SetProjectBusyAsync", locked, false)!);
                    }
                    finally
                    {
                        pending.TrySetResult(true);
                    }
                    Until(() => Find("Checkpoint-3") == null && Find("DeleteCheckpoint-2")?.IsEffectivelyEnabled == true, 40);
                    Check(dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Checkpoint #2"),
                        "Deleting the latest checkpoint selects the next available milestone");
                    Check(store.DeletionIdentity(one.Folder) == survivor && ReferenceEquals(Property(files, "Engine"), liveSession),
                        "Deleting a checkpoint preserves the surviving folder and live engine session");
                    Check((bool)Property(project, "HistoryBusy") == false && (bool)Call(project, "UpdateFileBusy", false, false)! == false,
                        "Deletion releases its reservation for subsequent work");
                    Click("DeleteCheckpoint-1");
                    Until(() => PromptReady("Delete checkpoint?"), 20);
                    ConfirmRecycle();
                    Until(() => Find("Checkpoint-1") == null && Find("DeleteCheckpoint-2")?.IsEffectivelyEnabled == true, 40);
                    Click("DeleteCheckpoint-2");
                    Until(() => PromptReady("Delete checkpoint?"), 20);
                    ConfirmRecycle();
                    Until(() => Find("Checkpoint-2") == null && Find("NewCheckpoint")?.IsEnabled == true, 40);
                    Check(store.List().Count == 0 && Find("RestoreCheckpoint") == null,
                        "Deleting the final checkpoint shows the empty state and permits a fresh checkpoint");
                    Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(liveGame)
                        && File.ReadAllBytes(Path.Combine(folder, "state/base.html")).SequenceEqual(liveBase),
                        "Actual Recycle Bin checkpoint deletion leaves the live game and history base byte-exact");
                    Save("checkpoints-after-delete.png");

                    return;

                    bool PromptReady(string title)
                        => owner.OwnedWindows.Any(window => window.Title == title && window.GetVisualDescendants().OfType<Button>()
                            .Any(button => AutomationProperties.GetAutomationId(button) == "CheckpointDeleteBack")
                            && window.GetVisualDescendants().OfType<Border>().Any(border => AutomationProperties.GetAutomationId(border) == "CheckpointDeleteConfirmSurface"
                                && border.IsHitTestVisible && border.Opacity > 0.99));

                    void ConfirmRecycle()
                    {
                        var prompt = owner.OwnedWindows.Single(window => window.Title == "Delete checkpoint?");
                        prompt.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "CheckpointDeleteRecycle")
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }

                    void ExerciseDeletionDialog(bool offer, bool accept)
                    {
                        var method = App.GetType("GameStudio.App.CheckpointDeleteView")!.GetMethod("ShowAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

                        var failure = offer
                            ? "Fixture recycle failure"
                            : null;

                        var warning = offer
                            ? "Fixture recycle failure"
                            : "cannot be undone";

                        var context = offer
                            ? "checkpoint-delete-offer"
                            : "checkpoint-delete-permanent";

                        var task = (Task<bool>)method.Invoke(null, new object?[] { dialog, store.List().First(), true, failure, offer })!;
                        Until(() => PromptReady("Delete checkpoint permanently?"), 15);
                        var prompt = owner.OwnedWindows.Single(window => window.Title == "Delete checkpoint permanently?");
                        var safe = prompt.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "CheckpointDeleteBack");
                        Check(safe.IsDefault && safe.IsCancel, "Permanent-delete stages retain Back/Escape as the safe default");
                        Check(prompt.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text?.Contains(warning, StringComparison.Ordinal) == true),
                            "The permanent-delete stage explains the recycle failure or irreversible action");
                        Check(ComposedAlignmentChecks.Audit(prompt, context) == 0,
                            "Permanent-delete stage buttons retain painted icon/caption alignment");

                        var id = accept
                            ? offer
                                ? "CheckpointDeleteOfferPermanent"
                                : "CheckpointDeletePermanent"
                            : "CheckpointDeleteBack";

                        prompt.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == id)
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Program.Pump(task);
                        Check(task.Result == accept, "Each permanent-delete stage returns only the user's explicit choice");
                    }
                }

                var stagePills = dialog.GetVisualDescendants().OfType<Border>()
                    .Where(border => AutomationProperties.GetAutomationId(border)?.StartsWith("CheckpointStage-", StringComparison.Ordinal) == true).ToArray();

                Save("checkpoint-facts-layout.png");
                Check(stagePills.Length >= 4 && stagePills.All(pill => Math.Abs(pill.Bounds.Width - 100) < 0.1),
                    "All Alpha, Beta and Release pills have the same rendered width");
                Check(stagePills.All(pill =>
                {
                    var label = (Control)pill.Child!;
                    var center = label.TranslatePoint(new Point(label.Bounds.Width / 2, 0), pill)!.Value.X;

                    return Math.Abs(center - pill.Bounds.Width / 2) < 0.6;
                }), "Every stage pill centers its complete icon-and-label group");
                Check(stagePills.Select(pill => ((TextBlock)((Panel)pill.Child!).Children[1]).Foreground).Distinct().Count() == 1
                    && stagePills.Select(pill => ((Panel)pill.Child!).Children[0].GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().First().Stroke).Distinct().Count() == 3,
                    "Stage text remains neutral while Alpha, Beta and Release icons use distinct colours");
                var facts = dialog.GetVisualDescendants().OfType<Grid>().Single(grid => AutomationProperties.GetAutomationId(grid) == "CheckpointFacts");
                Check(facts.Children.Count == 5 && facts.ColumnDefinitions.Count == 5,
                    "Wide checkpoint details show five aligned fact tiles");
                Save("checkpoints-browse-default.png");
                App.GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { "Plum" });
                Program.Pump(Task.Delay(100));
                Save("checkpoints-browse-plum.png");
                App.GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { "Default" });
                Click("Checkpoint-2");
                Until(() => Find("PlayCheckpoint") != null, 10);
                Click("PlayCheckpoint");
                Until(() => dialog.GetVisualDescendants().Any(item => item.GetType().Name == "BrowserView"
                    && Program.Field(item, "_controller") != null), 30);
                Click("Checkpoint-1");
                Until(() => dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Checkpoint #1")
                    && Find("PlayCheckpoint")?.IsEnabled == true, 20);
                Check(dialog.GetVisualDescendants().All(item => item.GetType().Name != "BrowserView"),
                    "Selecting another checkpoint cancels startup and removes its native browser");
                Click("Checkpoint-2");
                Until(() => Find("PlayCheckpoint") != null, 10);
                Click("PlayCheckpoint");
                object? previewBrowser = null;
                Until(() =>
                {
                    previewBrowser = dialog.GetVisualDescendants().FirstOrDefault(item => item.GetType().Name == "BrowserView");
                    return previewBrowser != null && Program.Field(previewBrowser, "_controller") != null;
                }, 60);
                var core = ((CoreWebView2Controller)Program.Field(previewBrowser!, "_controller")).CoreWebView2;
                Until(() =>
                {
                    var ready = core.ExecuteScriptAsync("!!document.querySelector('#gameFrame:not([hidden])')&&document.getElementById('gameFrame').srcdoc.length>0&&document.getElementById('workspaceLoading').hidden&&document.documentElement.dataset.checkpointPhase==='ready'");
                    Program.Pump(ready);
                    return ready.Result == "true";
                }, 60);
                Until(() => Find("PlayCheckpoint")!.IsEnabled
                    && Find("PlayCheckpoint")!.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Stop"), 40);
                Check(true, "Play becomes an enabled Stop action once the screenshot-to-game transition finishes");
                Check(core.Settings.IsWebMessageEnabled == false, "Checkpoint browser has no native WebMessage bridge");

                var denied = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
                {
                    expression = "gameStudioDesktop.request('engine',{json:JSON.stringify({channel:'test',sessionId:'preview',requestId:'1',action:'save',kind:'user',key:'slot-1'})}).then(x=>JSON.parse(x.value))",
                    awaitPromise = true, returnByValue = true
                }));

                Program.Pump(denied);
                Check(denied.Result.Contains("read-only", StringComparison.Ordinal) && denied.Result.Contains("false", StringComparison.Ordinal),
                    "Read-only checkpoint host explicitly rejects persistent writes");

                var read = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
                {
                    expression = "gameStudioDesktop.request('engine',{json:JSON.stringify({channel:'test',sessionId:'preview',requestId:'2',action:'read',kind:'user',key:'slot-1'})}).then(x=>JSON.parse(x.value).result.payload.level)",
                    awaitPromise = true, returnByValue = true
                }));

                Program.Pump(read);
                Check(read.Result.Contains("\"value\":2", StringComparison.Ordinal), "Preview reads the selected checkpoint's frozen private save rather than current progress");
                Program.Pump(Task.Delay(2000));
                var treeTask = core.CallDevToolsProtocolMethodAsync("Page.getFrameTree", "{}");
                Program.Pump(treeTask);
                using var frameTree = JsonDocument.Parse(treeTask.Result);
                var frameId = frameTree.RootElement.GetProperty("frameTree").GetProperty("childFrames")[0].GetProperty("frame").GetProperty("id").GetString();
                var worldTask = core.CallDevToolsProtocolMethodAsync("Page.createIsolatedWorld", JsonSerializer.Serialize(new { frameId, worldName = "checkpoint-key-check" }));
                Program.Pump(worldTask);
                using var world = JsonDocument.Parse(worldTask.Result);
                var contextId = world.RootElement.GetProperty("executionContextId").GetInt32();

                dialog.Activate();
                Until(() => dialog.IsActive, 10);
                Program.Pump((Task)Call(previewBrowser!, "FocusResourcePreviewAsync")!);
                Until(() =>
                {
                    var focus = core.ExecuteScriptAsync("document.hasFocus() && document.activeElement===document.getElementById('gameFrame')");
                    Program.Pump(focus);

                    return focus.Result == "true";
                }, 10);

                var listen = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
                {
                    contextId, expression = "document.addEventListener('keydown', e=>document.body.dataset.checkpointKey=e.key,{once:true,capture:true})"
                }));

                Program.Pump(listen);
                var key = core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", JsonSerializer.Serialize(new { type = "keyDown", key = "ArrowUp", code = "ArrowUp", windowsVirtualKeyCode = 38 }));
                Program.Pump(key);
                Program.Pump(Task.Delay(100));
                Program.Pump(core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", JsonSerializer.Serialize(new { type = "keyUp", key = "ArrowUp", code = "ArrowUp", windowsVirtualKeyCode = 38 })));
                var received = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { contextId, expression = "document.body.dataset.checkpointKey", returnByValue = true }));
                Program.Pump(received);
                Check(received.Result.Contains("ArrowUp", StringComparison.Ordinal), "Play hands keyboard input to the sandboxed checkpoint game");
                using (var output = File.Create(Path.Combine(AppContext.BaseDirectory, threeDimensional
                    ? "checkpoints-3d-game-preview.png"
                    : "checkpoints-game-preview.png")))
                    Program.Pump(core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output));
                CheckpointEditorChecks.Exercise(core, threeDimensional);
                var firstBrowser = previewBrowser;
                Click("PlayCheckpoint");
                Until(() => dialog.GetVisualDescendants().Any(item => AutomationProperties.GetAutomationId(item) == "CheckpointTransitionFrame")
                    && (bool)Program.Field(firstBrowser!, "_engineClosing"), 15);
                Save("checkpoints-game-to-snap-transition.png");
                Check(owner.OwnedWindows.Count == 1,
                    "The captured game frame is present before transition, with its native browser closed and no extra window");
                Until(() => Find("PlayCheckpoint")!.IsEnabled
                    && Find("PlayCheckpoint")!.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Play read-only"), 15);
                Check((bool)Program.Field(firstBrowser!, "_engineClosing") && Find("CheckpointScreenshot") != null,
                    "Stop closes the live browser and returns to the frozen CRT screenshot without another window");
                Save("checkpoints-stopped.png");
                Click("PlayCheckpoint");
                Until(() => Find("PlayCheckpoint")!.IsEnabled
                    && Find("PlayCheckpoint")!.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Stop"), 45);
                previewBrowser = dialog.GetVisualDescendants().First(item => item.GetType().Name == "BrowserView");
                core = ((CoreWebView2Controller)Program.Field(previewBrowser, "_controller")).CoreWebView2;
                CheckpointEditorChecks.FreshAndEdit(core);
                Click("Checkpoint-1");
                Until(() => Find("PlayCheckpoint") != null, 10);
                Check((bool)Program.Field(previewBrowser!, "_engineClosing"), "Switching checkpoints closes the previous preview browser");
                Click("PlayCheckpoint");
                Until(() => Find("PlayCheckpoint")!.IsEnabled
                    && Find("PlayCheckpoint")!.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Stop"), 45);
                var switchedBrowser = dialog.GetVisualDescendants().First(item => item.GetType().Name == "BrowserView");
                var switchedCore = ((CoreWebView2Controller)Program.Field(switchedBrowser, "_controller")).CoreWebView2;
                CheckpointEditorChecks.FreshAndEdit(switchedCore);
                Click("PlayCheckpoint");
                Until(() => Find("PlayCheckpoint")!.IsEnabled
                    && Find("PlayCheckpoint")!.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Play read-only"), 15);
                Check(owner.OwnedWindows.Count == 1, "Preview transitions create no additional form or popup window");
                Check(frozen.All(file => ContentIdentity.Hash(File.ReadAllBytes(file.Key)) == file.Value.Hash
                    && File.GetLastWriteTimeUtc(file.Key) == file.Value.Modified), "Browsing and playing leave checkpoint bytes and modification times untouched");
                var activeSave = privateRecords.ReadAsync("user", "slot-1");
                Program.Pump(activeSave);
                Check(activeSave.Result!.PayloadJson.Contains("3", StringComparison.Ordinal), "Preview play cannot overwrite the active working game's private save");
                owner.Width = 1120;
                Program.Pump(Task.Delay(150));
                facts = dialog.GetVisualDescendants().OfType<Grid>().Single(grid => AutomationProperties.GetAutomationId(grid) == "CheckpointFacts");
                Save("checkpoints-medium-facts.png");
                Console.WriteLine($"Medium facts: {facts.Bounds}, columns {facts.ColumnDefinitions.Count}");
                Check(facts.ColumnDefinitions.Count == 3 && facts.Children.All(tile => tile.Bounds.Width > 0
                    && tile.Bounds.Right <= facts.Bounds.Width + 1 && tile.Bounds.Bottom <= facts.Bounds.Height + 1),
                    "Medium checkpoint facts wrap into three columns without clipping any tile");
                owner.Width = 760;
                owner.Height = 760;
                Program.Pump(Task.Delay(150));
                var card = dialog.GetVisualDescendants().OfType<Border>().First(border => border.CornerRadius.TopLeft == 18);
                Check(card.Bounds.Width <= owner.ClientSize.Width - 48, "Checkpoint overlay stays inside a compact application window");
                facts = dialog.GetVisualDescendants().OfType<Grid>().Single(grid => AutomationProperties.GetAutomationId(grid) == "CheckpointFacts");
                Save("checkpoints-compact.png");
                Console.WriteLine($"Compact facts: {facts.Bounds}, columns {facts.ColumnDefinitions.Count}");
                Check(facts.ColumnDefinitions.Count == 2 && facts.Children.All(tile => tile.Bounds.Width > 0
                    && tile.Bounds.Right <= facts.Bounds.Width + 1 && tile.Bounds.Bottom <= facts.Bounds.Height + 1),
                    "Compact checkpoint facts wrap into two columns without clipping any tile");
                owner.Width = 1520;
                owner.Height = 960;
                Program.Pump(Task.Delay(80));
                // Change private state to enable creation, then reopen the overlay for a fresh availability snapshot.
                Click("PlayCheckpoint");
                Until(() => dialog.GetVisualDescendants().Any(item => item.GetType().Name == "BrowserView"
                    && Program.Field(item, "_controller") != null), 30);
                dialog.Close();
                Program.Pump(show);
                Check(owner.OwnedWindows.All(window => window.Title != "Checkpoints"),
                    "Closing during startup drains the preview without creating or leaving another window");
                current = privateRecords.ReadAsync("user", "slot-1");
                Program.Pump(current);
                Program.Pump(privateRecords.WriteAsync("user", "slot-1", "{\"level\":4}", current.Result!.Revision));

                show = (Task)App.GetType("GameStudio.App.CheckpointsView")!.GetMethod("ShowAsync", BindingFlags.Static | BindingFlags.NonPublic)!
                    .Invoke(null, new object[] { owner, project, content, (Func<bool>)(() => false) })!;

                Until(() => owner.OwnedWindows.Any(window => window.Title == "Checkpoints"), 20);
                dialog = owner.OwnedWindows.Single(window => window.Title == "Checkpoints");
                Until(() => Find("NewCheckpoint")?.IsEnabled == true, 20);
                Until(() => Find("CheckpointsSurface")?.IsHitTestVisible == true, 10);
                Click("NewCheckpoint");
                Until(() => Find("CheckpointOperationProgress")?.Bounds.Width > 0, 10);
                Save("checkpoints-preparing.png");
                Until(() => Find("CheckpointDescription") != null, 60);
                Check(Find("SaveCheckpoint")!.IsEnabled == false, "Description and a tag are both required before saving");
                Save("checkpoints-create.png");
                ((TextBox)Find("CheckpointDescription")!).Text = "Visual acceptance checkpoint";
                var alpha = dialog.GetVisualDescendants().OfType<Button>().First(button => button.Content is StackPanel panel && panel.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Alpha"));
                alpha.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(Find("SaveCheckpoint")!.IsEnabled, "Valid description and tag enable Save checkpoint");
                Click("SaveCheckpoint");
                Until(() => Find("CheckpointOperationProgress")?.Bounds.Width > 0, 10);
                Save("checkpoints-saving.png");
                Until(() => Find("Checkpoint-4") != null && Find("PlayCheckpoint") != null, 60);
                modeChecks.CheckNoWarnings("Checkpoint preparation and creation");
                Check(new CheckpointStore(folder).List().Count == 4, "The overlay saves a real checkpoint and refreshes its cards");
                Click("Checkpoint-2");
                Until(() => Find("RestoreCheckpoint") != null, 10);
                Click("RestoreCheckpoint");
                Until(() => owner.OwnedWindows.Any(window => window.Title == "Restore checkpoint?"), 10);
                var confirmation = owner.OwnedWindows.Single(window => window.Title == "Restore checkpoint?");
                WaitForRestore(confirmation);
                var warning = string.Join(" ", confirmation.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text));
                Check(warning.Contains("#3", StringComparison.Ordinal) && warning.Contains("#4", StringComparison.Ordinal),
                    "Restore confirmation identifies the actual newer checkpoints that will be deleted");
                var no = confirmation.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "CheckpointRestoreNo");
                var question = confirmation.GetVisualDescendants().OfType<TextBlock>().Single(text => AutomationProperties.GetAutomationId(text) == "CheckpointRestoreQuestion");
                var questionText = string.Concat(question.Inlines!.OfType<Run>().Select(run => run.Text));
                Check(questionText == "Restore checkpoint #2 for " + gameName + "?"
                    && question.Inlines!.OfType<Run>().Single(run => run.Text == gameName).FontWeight == FontWeight.Bold
                    && warning.Contains("Prompts, resource libraries", StringComparison.Ordinal) == false,
                    "Restore question uses a bold game name without added brackets and omits unrelated assurances");
                var noText = no.GetVisualDescendants().OfType<TextBlock>().Single();
                var noIcon = no.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().First();
                // Match StudioIcons' painted bounds and StudioIconCaptionView's device-pixel axis.
                var pen = new Pen(noIcon.Stroke!, noIcon.StrokeThickness, lineCap: noIcon.StrokeLineCap, lineJoin: noIcon.StrokeJoin);
                var painted = noIcon.RenderedGeometry!.GetWidenedGeometry(pen).Bounds.Center;
                var noInkCentre = noIcon.TranslatePoint(painted, confirmation)!.Value.Y;
                var textCentre = noText.TranslatePoint(new Point(0, (double)noText.GetType().GetProperty("AlignmentCentre")!.GetValue(noText)!), confirmation)!.Value.Y;
                var scale = confirmation.RenderScaling;
                var axis = Math.Floor(textCentre * scale) / scale;
                Check(Math.Abs(noInkCentre - axis) * scale < 0.1,
                    $"The No action centres the shared back arrow beside its label (arrow {noInkCentre}, caption {textCentre}, axis {axis})");

                var close = confirmation.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == "CheckpointRestoreConfirmClose");

                var closeIcon = close.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().First();
                var closeCentre = closeIcon.TranslatePoint(closeIcon.RenderedGeometry!.Bounds.Center, close)!.Value;
                Check(Math.Abs(closeCentre.Y - close.Bounds.Height / 2) < 0.05,
                    "The circular close X retains its measured vertical centre");

                using (var image = new RenderTargetBitmap(new PixelSize((int)confirmation.ClientSize.Width, (int)confirmation.ClientSize.Height)))
                {
                    image.Render(confirmation);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "checkpoint-restore-confirmation.png"));
                }
                Check(no.IsDefault, "No is the safe default for destructive restoration");
                no.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => owner.OwnedWindows.All(window => window.Title != "Restore checkpoint?"), 10);
                Check(new CheckpointStore(folder).List().Count == 4, "Declining restore leaves every checkpoint untouched");
                Click("RestoreCheckpoint");
                Until(() => owner.OwnedWindows.Any(window => window.Title == "Restore checkpoint?"), 10);
                confirmation = owner.OwnedWindows.Single(window => window.Title == "Restore checkpoint?");
                WaitForRestore(confirmation);
                confirmation.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "CheckpointRestoreYes")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => Find("Checkpoint-4") == null && Find("Checkpoint-2") != null && Find("PlayCheckpoint") != null, 60);
                Check(new CheckpointStore(folder).List().Count == 2, "Confirmed restore replaces working state and removes the newer checkpoints through the real UI");
                Until(() => (bool)Property(project, "HistoryBusy") == false, 60);
                Save("checkpoints-restored.png");
                modeChecks.CheckNoWarnings("Checkpoint restore");
                var sourceGame = File.ReadAllBytes(Path.Combine(folder, "game.html"));
                Directory.CreateDirectory(Path.Combine(root, "Workspace", "games", gameName + " (2)"));
                Click("Checkpoint-2");
                Until(() => Find("NewGameFromCheckpoint") != null, 10);
                Check(Find("NewGameFromCheckpoint")!.IsVisible, "Selected checkpoints expose the third New game from checkpoint footer action");
                Save("checkpoints-new-game-footer.png");
                Click("NewGameFromCheckpoint");
                Until(() => dialog.OwnedWindows.Any(window => window.Title == "New game from checkpoint"), 20);
                var naming = dialog.OwnedWindows.Single(window => window.Title == "New game from checkpoint");
                var input = naming.GetVisualDescendants().OfType<TextBox>().Single(text => AutomationProperties.GetAutomationId(text) == "NativeNewGameName");
                var submit = naming.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "NativeNewGameCreate");
                Check(input.Text == gameName + " (3)", "Checkpoint new-game dialog suggests the next available name and allows editing");
                input.Text = "../unsafe";
                submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => input.IsEnabled, 20);
                Check(naming.IsVisible && input.Text == "../unsafe", "An unsafe name leaves the creation dialog and its draft intact for correction");
                input.Text = gameName + " (3)";
                submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(naming.GetVisualDescendants().OfType<StackPanel>().Single(panel => AutomationProperties.GetAutomationId(panel) == "NewGameProgress").IsVisible,
                    "Creation immediately reveals its shared spinner and phase/progress UI before copying");
                Until(() => dialog.IsVisible == false, 60);
                Program.Pump(show);
                var created = ((Task<string?>)show).Result;
                Check(created == gameName + " (3)", "Successful creation closes the overlay and returns the new game for normal opening");
                var newFolder = Path.Combine(root, "Workspace", "games", created!);
                CheckpointGameViewChecks.CheckFork(newFolder, new CheckpointStore(folder).ReadGame(two.Folder));
                Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(sourceGame) && new CheckpointStore(folder).List().Count == 2,
                    "Creating a new game leaves the original game and retained checkpoints untouched");
            }
            finally
            {
                dialog?.Close();
                var profile = Program.Field(browser, "_previewProcess");

                var cache = profile == null
                    ? null
                    : (string)Program.Field(profile, "_profilePath");

                Call(browser, "CloseBrowser");
                ((IDisposable)files).Dispose();
                Program.Pump((Task)Property(files, "EngineCompletion"), 30);
                owner.Close();
                var drain = App.GetType("GameStudio.App.GamePreviewProcess")!.GetMethod("DrainTemporaryAsync")!;

                Program.Pump((Task)drain.Invoke(null, null)!, 20);
                if (cache != null && threeDimensional)
                    Check(Directory.Exists(cache) == false, "Closing the deep workspace releases its temporary WebView2 cache");

                App.GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { "Default" });
            }
            Console.WriteLine("PASS checkpoint UI, theme, preview and creation checks. Fixture: " + root);

            Control? Find(string id)
                => dialog?.GetVisualDescendants().OfType<Control>().FirstOrDefault(item => AutomationProperties.GetAutomationId(item) == id);

            void Click(string id)
                => ((Button)(Find(id)
                    ?? throw new InvalidOperationException("Missing " + id))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            void Save(string name)
            {
                using var image = new RenderTargetBitmap(new PixelSize((int)dialog!.ClientSize.Width, (int)dialog.ClientSize.Height));
                image.Render(dialog);
                image.Save(Path.Combine(AppContext.BaseDirectory, threeDimensional
                    ? name.Replace("checkpoints-", "checkpoints-3d-", StringComparison.Ordinal)
                    : name));
            }
        }

        private static object? Call(object target, string name, params object[] args)
            => target.GetType().GetMethod(name)!.Invoke(target, args);

        private static object Property(object target, string name)
            => target.GetType().GetProperty(name)!.GetValue(target)!;

        private static void WaitForRestore(Window confirmation)
        {
            // The footer is present before the scroll viewer has realised the warning.
            Until(() => confirmation.GetVisualDescendants().OfType<Border>().Any(surface =>
                AutomationProperties.GetAutomationId(surface) == "CheckpointRestoreConfirmSurface"
                && surface.IsHitTestVisible && surface.Opacity == 1), 10);
        }

        private static void Until(Func<bool> predicate, int seconds)
        {
            var deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (predicate() == false)
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException(
                        "Checkpoint UI did not reach the expected state.");
                Program.Pump(Task.Delay(30));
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
