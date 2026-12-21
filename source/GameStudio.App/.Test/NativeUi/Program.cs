using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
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
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    /// <summary>Dispatches the requested native UI scenario and manages its test lifetime.</summary>
    internal static class Program
    {
        private static readonly Assembly AppAssembly = Assembly.Load("GameStudio.App");

        [STAThread]
        public static void Main(string[] args)
        {
            GameStudio.Engine.ContainerCodec.Bridge = GameStudio.Engine.TestUserPlanner.Instance;

            try
            {
                FixtureProcessJob.Attach();
                Run(args);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                Environment.ExitCode = 1;
            }
        }

        private static void Run(string[] args)
        {
            var startupArgs = Array.IndexOf(args, "--installed-bootstrap") >= 0 || Array.IndexOf(args, "--demo-restore") >= 0
                ? Array.Empty<string>()
                : new[] { "--authoring" };

            AppAssembly.GetType("GameStudio.App.StudioRuntime")!.GetMethod("Configure")!.Invoke(null,
                new object[] { args is ["--recovery-ui"]
                    ? new[] { "--workspace-changes" }
                    : args is ["--recovery-resume"] or ["--recovery-blocked"]
                        ? new[] { "--workspace-changes-resume" }
                        : args is ["--new-user"]
                            ? new[] { "--new-user" }
                            : startupArgs });

            if (args.Length == 1 && args[0] == "--startup-policy")
            {
                StartupPolicyChecks.Run();

                return;
            }

            AppBuilder.Configure<TestApp>().UsePlatformDetect().SetupWithoutStarting();
            if (args.Length == 1 && args[0] == "--broken-game-repair")
            {
                BrokenGameRepairChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] == "--broken-game-apply")
            {
                BrokenGameRepairChecks.RunApply();

                return;
            }
            if (Array.IndexOf(args, "--webview-first-paint") >= 0)
            {
                WebViewFirstPaintChecks.Run();

                return;
            }
            Application.Current!.Styles.Add((Styles)AppAssembly.GetType("GameStudio.App.StudioStyles")!.GetMethod("Create")!.Invoke(null, null)!);
            if (args.Length == 1 && args[0] == "--inset-prompt-controls")
            {
                InsetPromptControlsChecks.Run(true);

                return;
            }

            if (args.Length == 1 && args[0] == "--resource-tab")
            {
                ResourceTabChecks.Run();

                return;
            }

            if (args.Length == 1 && args[0] == "--resource-picker")
            {
                ResourceChecks.RunPicker();

                return;
            }

            if (args.Length == 1 && args[0] == "--resource-mode")
            {
                ResourceModeChecks.Run();

                return;
            }

            if (args.Length == 1 && args[0] == "--multipart-ui")
            {
                MultipartUploadChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] == "--game-tab-controls")
            {
                GameTabChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] == "--game-tab-session")
            {
                GameTabChecks.RunSession();

                return;
            }
            if (args.Length == 1 && args[0] == "--preview-warnings")
            {
                GamePreviewIsolationChecks.Run(warningsOnly: true);

                return;
            }
            if (args.Length == 1 && args[0] == "--game-preview-isolation")
            {
                GamePreviewIsolationChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] == "--empty-workspace")
            {
                EmptyWorkspaceChecks.Run();

                return;
            }
            if (args is ["--new-user"] or ["--recovery-ui"] or ["--recovery-resume"] or ["--recovery-blocked"])
            {
                var bridge = AppAssembly.GetType("GameStudio.App.EngineBridgeService")!;
                bridge.GetMethod("Start")!.Invoke(null, null);

                try
                {
                    RecoveryChecks.Window(args[0]);
                }
                finally
                {
                    bridge.GetMethod("Stop")!.Invoke(null, null);
                }

                return;
            }
            if (args.Length == 1 && args[0] == "--game-recovery")
            {
                RecoveryChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] == "--demo-restore")
            {
                LandingChecks.RestoreMenu();

                return;
            }
            if (args.Length == 1 && args[0] == "--landing")
            {
                LandingChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] == "--demo-fixtures")
            {
                DemoFixtureChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] is "--alignment-viewer" or "--alignment-viewer-smoke")
            {
                AlignmentViewerChecks.Run(args[0] == "--alignment-viewer-smoke");

                return;
            }
            if (args.Length == 1 && args[0] == "--alignment-checks")
            {
                IconAlignmentChecks.Run();
                PanelToggleChecks.Run(true);
                DropdownHeadingChecks.Run();
                ComposedAlignmentChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] is "--composed-alignment" or "--button-controls")
            {
                ComposedAlignmentChecks.Run(args[0] == "--button-controls");

                return;
            }
            if (args.Length == 1 && args[0] == "--icon-alignment")
            {
                IconAlignmentChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] == "--creation-composer")
            {
                CreationComposerChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] == "--creation-workflow")
            {
                MainResourceChecks.Run(creationOnly: true);

                return;
            }
            if (args.Length == 3 && args[0] == "--webview-cleanup-child")
            {
                WebViewCleanupChecks.Child(args[1], args[2]);

                return;
            }
            if (args.Length == 1 && args[0] == "--webview-cleanup")
            {
                WebViewCleanupChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] == "--webview-lifetime")
            {
                WebViewLifetimeChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] is "--startup-game-surface" or "--startup-game-surface-real" or "--startup-game-surface-profile")
            {
                StartupGameSurfaceChecks.Run(args[0] != "--startup-game-surface",
                    args[0].EndsWith("-profile", StringComparison.Ordinal));

                return;
            }
            if (args.Length >= 3 && args[0] == "--startup-game-surface-probe")
            {
                var seconds = int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
                if (seconds < 1 || seconds > 60)
                    throw new ArgumentOutOfRangeException(nameof(args));

                StartupGameSurfaceChecks.Run(true, false, args.Skip(2).ToArray(), seconds);

                return;
            }
            if (args.Length == 1 && args[0] == "--copy-game")
            {
                MainResourceChecks.Run(copiesOnly: true);

                return;
            }
            if (Array.IndexOf(args, "--snapshots") >= 0)
            {
                SnapshotViewChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--snapshot-upload") >= 0)
            {
                try
                {
                    MainResourceChecks.Run(true);
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                    Environment.ExitCode = 1;
                }

                return;
            }
            if (Array.IndexOf(args, "--new-game-view") >= 0)
            {
                NewGameViewChecks.Run(args.Length == 2 && args[0] == "--new-game-view"
                    ? args[1]
                    : null);

                return;
            }

            if ((args.Length == 3 || args.Length == 4 && (args[3] == "--wait-for-debugger" || args[3] == "--hold-publication"))
                && args[0] == "--layout-save-performance")
            {
                if (args.Length == 4 && args[3] == "--wait-for-debugger")
                {
                    Console.WriteLine("Waiting for debugger on isolated fixture process " + Environment.ProcessId);
                    var deadline = Stopwatch.StartNew();
                    while (Debugger.IsAttached == false && deadline.Elapsed < TimeSpan.FromSeconds(45))
                        Thread.Sleep(100);

                    if (Debugger.IsAttached == false)
                    {
                        Console.Error.WriteLine("No debugger attached to the private harness within 45 seconds.");
                        Environment.ExitCode = 1;

                        return;
                    }
                }

                try
                {
                    LayoutSavePerformanceChecks.Run(args[1], args[2], args.Length == 4 && args[3] == "--hold-publication");
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                    Environment.ExitCode = 1;
                }

                return;
            }

            if (Array.IndexOf(args, "--checkpoint-readiness") >= 0)
            {
                CheckpointReadinessChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--delete-permanent") >= 0)
            {
                GamePermanentDeleteChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--history-save-cards") >= 0)
            {
                HistorySaveCardChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--count-wording") >= 0)
            {
                CountWordingChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--checkpoint-new-game-3d") >= 0)
            {
                CheckpointViewChecks.Run(threeDimensional: true, newGameOnly: true);

                return;
            }
            if (Array.IndexOf(args, "--checkpoint-new-game") >= 0)
            {
                CheckpointViewChecks.Run(newGameOnly: true);

                return;
            }
            if (Array.IndexOf(args, "--checkpoints-3d") >= 0)
            {
                CheckpointViewChecks.Run(true, sourceProjects: args.Length == 2
                    ? args[1]
                    : null);
                return;
            }
            if (Array.IndexOf(args, "--checkpoint-delete") >= 0)
            {
                CheckpointViewChecks.Run(deletionOnly: true);

                return;
            }
            if (Array.IndexOf(args, "--checkpoints") >= 0)
            {
                CheckpointViewChecks.Run(sourceProjects: args.Length == 2
                    ? args[1]
                    : null);
                return;
            }
            if (Array.IndexOf(args, "--staged-updates") >= 0)
            {
                StagedUpdateChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--open-game-previews") >= 0)
            {
                OpenGameChooserChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--agent-focus-stress") >= 0)
            {
                AgentPagePersistenceChecks.Run(10);

                return;
            }
            if (Array.IndexOf(args, "--agent-removal-stress") >= 0)
            {
                AgentRemovalChecks.Run(30);

                return;
            }
            if (args.Length == 1 && args[0] == "--agent-recovery")
            {
                AgentPagePersistenceChecks.Run(recoveryOnly: true);

                return;
            }
            if (Array.IndexOf(args, "--agent-pages") >= 0)
            {
                AgentPagePersistenceChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--app-fullscreen") >= 0)
            {
                AppFullscreenChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--installed-bootstrap") >= 0)
            {
                RootBootstrapChecks.Installed();

                return;
            }
            if (Array.IndexOf(args, "--root-switch") >= 0)
            {
                RootBootstrapChecks.Switch();

                return;
            }
            if (Array.IndexOf(args, "--dropdown-headings") >= 0)
            {
                DropdownHeadingChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--compact-left") >= 0)
            {
                CompactLeftChecks.Run();

                return;
            }
            if (args.Length == 1 && args[0] is "--bridge-close" or "--bridge-lifetime" or "--bridge-soak" or "--bridge-loss" or "--bridge-retention" or "--bridge-limit" or "--bridge-alloc")
            {
                new BridgeSoakChecks().Run(args[0]);

                return;
            }
            if (args.Length == 2 && args[0] == "--save-isolation")
            {
                SaveIsolationChecks.Run(Guid.ParseExact(args[1], "N"));

                return;
            }
            if (Array.IndexOf(args, "--local-content") >= 0)
            {
                LocalContentChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--low-profile-scrollbars") >= 0)
            {
                LowProfileScrollChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--scroll-spacing") >= 0)
            {
                ScrollSpacingChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--scroll-cursors") >= 0)
            {
                ScrollCursorChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--cancel-colours") >= 0)
            {
                CancelColourPreviewChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--back-colours") >= 0)
            {
                ThemeChecks.RunBackColours();

                return;
            }
            if (Array.IndexOf(args, "--highlights") >= 0)
            {
                ThemeChecks.Highlights();

                return;
            }
            if (Array.IndexOf(args, "--themes") >= 0)
            {
                ThemeChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--resource-transport") >= 0)
            {
                PreviewTransportChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--preview-loading") >= 0)
            {
                PreviewLoadingChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--markdown") >= 0)
            {
                MarkdownChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--resources") >= 0)
            {
                ResourceChecks.Run();
                MainResourceChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--resource-preview-snapshots") >= 0)
            {
                ResourceChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--main-resources") >= 0)
            {
                MainResourceChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--main-resources-cleanup-failure") >= 0)
            {
                try
                {
                    MainResourceChecks.Run(failCloseWarning: true);
                    throw new InvalidOperationException("The intentional fixture failure was not reached.");
                }
                catch (InvalidOperationException error) when (error.Message == "Intentional close-warning fixture failure.")
                {
                    Console.WriteLine("PASS Resource fixture closes cleanly after a failure with its close warning open.");
                }

                return;
            }
            if (Array.IndexOf(args, "--branding") >= 0)
            {
                BrandingChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--action-buttons") >= 0)
            {
                ActionButtonChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--round-buttons") >= 0)
            {
                RoundButtonChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--frame-geometry") >= 0)
            {
                FrameGeometryChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--delete-game") >= 0)
            {
                GameDeletionChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--panel-headings") >= 0)
            {
                PanelToggleChecks.Run(true);

                return;
            }
            if (Array.IndexOf(args, "--panel-toggle") >= 0)
            {
                PanelToggleChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--panel-overlay") >= 0)
            {
                PanelOverlayChecks.Run();
                return;
            }

            if (Array.IndexOf(args, "--native-history") >= 0)
            {
                try
                {
                    NativeHistoryChecks.Run();
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                    Environment.ExitCode = 1;
                }

                return;
            }
            if (Array.IndexOf(args, "--game-startup") >= 0)
            {
                GameStartupChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--agent-sleep") >= 0)
            {
                VerifyAgentSleep();

                return;
            }
            if (Array.IndexOf(args, "--agent-tooltips") >= 0)
            {
                ToolTipChecks.Run();
                AgentToolTipChecks.Run();
                AgentRemovalChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--rating-geometry") >= 0)
            {
                RatingGeometryChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--game-workspace-live") >= 0)
            {
                try
                {
                    GameWorkspaceLiveChecks.Run();
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                    Environment.ExitCode = 1;
                }

                return;
            }
            if (Array.IndexOf(args, "--game-workspace") >= 0)
            {
                try
                {
                    GameWorkspaceChecks.Run();
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                    Environment.ExitCode = 1;
                }

                return;
            }
            if (Array.IndexOf(args, "--per-game-browsers") >= 0)
            {
                PerGameBrowserChecks.Run();
                PerGameBrowserChecks.RunLive();

                return;
            }
            if (Array.IndexOf(args, "--camera-persistence") >= 0)
            {
                PerGameBrowserChecks.RunCameraPersistence();

                return;
            }
            if (Array.IndexOf(args, "--game-bounds") >= 0)
            {
                GameBoundsChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--game-fullscreen") >= 0)
            {
                GameFullscreenChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--agent-selection-icons") >= 0)
            {
                AgentSelectionChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--prompt-times-close") >= 0)
            {
                PromptTimesCloseChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--start-activity") >= 0)
            {
                StartActivityChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--phrase-book") >= 0)
            {
                PhraseBookChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--workspace-button") >= 0)
            {
                WorkspaceButtonChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--prompt-upload-caps") >= 0)
            {
                PromptUploadCapChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--busy-upload") >= 0)
            {
                PostingBusyChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--prompt-themes") >= 0)
            {
                PromptThemeChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--prompt-tab-style") >= 0)
            {
                PromptTabsChecks.Run(true);

                return;
            }
            if (Array.IndexOf(args, "--prompt-tabs") >= 0)
            {
                PromptTabsChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--disabled-style") >= 0)
            {
                DisabledStateChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--overlay-loading") >= 0)
            {
                OverlayLoadingChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--patch-preview") >= 0)
            {
                PatchPreviewChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--activity-details") >= 0)
            {
                ActivityDetailsChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--activity-board") >= 0)
            {
                ActivityBoardChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--check-pages") >= 0 || Array.IndexOf(args, "--read-code-cards") >= 0)
            {
                CheckPagesChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--card-arrivals") >= 0)
            {
                CardArrivalChecks.Run();
                ActivityBoardChecks.Run(false);
                HistorySaveCardChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--game-suspension") >= 0)
            {
                GameSuspensionChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--prompt-replacement") >= 0)
            {
                PromptReplacementChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--capture-diffs") >= 0)
            {
                PostingListeningChecks.Run(true);

                return;
            }
            if (Array.IndexOf(args, "--posting-listening") >= 0)
            {
                PostingListeningChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--toolbar-notice") >= 0)
            {
                ToolbarNoticeChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--agent-save-activities") >= 0)
            {
                AgentSaveActivityChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--composer-spacing") >= 0)
            {
                ComposerSpacingChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--composer-layout") >= 0)
            {
                ComposerLayoutChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--agent-settings-scroll") >= 0)
            {
                AgentSettingsScrollChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--agent-disabled-filter") >= 0)
            {
                AgentDisabledFilterChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--agent-settings-overlay") >= 0)
            {
                AgentSettingsOverlayChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--agent-add-row") >= 0)
            {
                AgentAddRowChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--agent-order") >= 0)
            {
                AgentOrderChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--source-dropdown") >= 0)
            {
                SourceReferenceChecks.Run(false);
                return;
            }

            if (Array.IndexOf(args, "--source-reference") >= 0)
            {
                SourceReferenceChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--commit-visibility") >= 0)
            {
                CommitVisibilityChecks.Run();
                return;
            }
            if (Array.IndexOf(args, "--apply-delay") >= 0)
            {
                CommitVisibilityChecks.Run(true);
                return;
            }
            if (Array.IndexOf(args, "--publishing") >= 0)
            {
                PublishingChecks.Run();
                return;
            }
            if (Array.IndexOf(args, "--toolbar-preview") >= 0 || Array.IndexOf(args, "--workspace-brand-preview") >= 0)
            {
                var preview = (Window)Create("MainWindowView");
                var toolbar = (Control)Field(preview, "_toolbar");
                ((TextBlock)Field(preview, "_folderLabel")).Text = @"C:\Sample\StudioLab\A deliberately long workspace path";
                var frame = (Border)Field(preview, "_toolbarFrame");
                var posting = (Control)Field(preview, "_postingBar");
                ((Panel)frame.Parent!).Children.Remove(frame);
                frame.VerticalAlignment = VerticalAlignment.Top;
                if (frame.BorderThickness.Bottom != 1)
                    throw new InvalidOperationException(
                        "The fixed toolbar requires its bottom divider.");
                foreach (var width in new[] { 1000, 1500 })
                {
                    var rows = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto") };
                    rows.Children.Add(frame);
                    Grid.SetRow(posting, 1);
                    rows.Children.Add(posting);
                    var content = new Border { Background = new SolidColorBrush(Color.Parse("#0B121D")), Child = rows };

                    var window = new Window
                    {
                        Width = width, Height = 140, ShowActivated = false,
                        SystemDecorations = SystemDecorations.None,
                        Position = new PixelPoint(-3000, 40), Content = content,
                        FontFamily = preview.FontFamily, FontSize = preview.FontSize, Foreground = preview.Foreground
                    };

                    window.Show();
                    Pump(Task.Delay(100));
                    var brand = toolbar.GetVisualDescendants().OfType<Image>().Single(image => AutomationProperties.GetAutomationId(image) == "WorkspaceBrandLogo");
                    var menu = toolbar.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == "StudioMenu");
                    var brandCentre = brand.TranslatePoint(new Point(brand.Bounds.Width / 2, brand.Bounds.Height / 2), toolbar)!.Value;
                    var menuCentre = menu.TranslatePoint(new Point(menu.Bounds.Width / 2, menu.Bounds.Height / 2), toolbar)!.Value;

                    if (brand.IsHitTestVisible || brand.Focusable || brand.Bounds.Size != new Size(32, 32)
                        || brandCentre.X >= menuCentre.X || Math.Abs(brandCentre.Y - menuCentre.Y) > 0.5
                        || RenderOptions.GetBitmapInterpolationMode(brand) != BitmapInterpolationMode.HighQuality)
                        throw new InvalidOperationException(
                            "The decorative GS logo must use high-quality scaling and align with the Studio menu.");

                    using (var image = new RenderTargetBitmap(new PixelSize(width, 140)))
                    {
                        image.Render(content);
                        image.Save(Path.Combine(AppContext.BaseDirectory, "toolbar-" + width + ".png"));
                    }
                    if (Array.IndexOf(args, "--workspace-brand-preview") >= 0)
                    {
                        Console.WriteLine("PASS Crisp decorative GS logo and Studio menu alignment at width " + width);
                        window.Content = null;
                        content.Child = null;
                        rows.Children.Clear();
                        window.Close();

                        continue;
                    }
                    var buttons = ((Panel)((Panel)toolbar).Children[1]).Children;
                    Console.WriteLine("Toolbar width " + width + ": " + string.Join("; ", buttons.Select(button => button.Bounds.ToString())));
                    Console.WriteLine("Group " + ((Control)buttons[0].Parent!).Bounds + "; toolbar " + toolbar.Bounds);
                    var sources = new[] { (Button)Field(posting, "_game"), (Button)Field(posting, "_screenshot"), (Button)Field(Field(posting, "_source"), "_open") };
                    Console.WriteLine("Upload heights: " + string.Join(", ", sources.Select(button => button.Bounds.Height)));
                    Console.WriteLine("Open/New heights: " + string.Join(", ", buttons.Select(button => button.Bounds.Height)));
                    if (buttons.Count != 3 || sources.Any(button => Math.Abs(button.Bounds.Height - buttons[0].Bounds.Height) > 0.5))
                        throw new InvalidOperationException(
                            "Attachment and Open/New button heights must match.");
                    var requestUpload = (Control)Field(posting, "_project");
                    var requestCamera = (Control)Field(posting, "_camera");
                    if (requestCamera.Bounds.Height != 36 || requestUpload.Bounds.Height != 52)
                        throw new InvalidOperationException(
                            "Inset post action and screenshot row retain 52- and 36-DIP heights.");
                    var actionGroup = (Control)buttons[0].Parent!;
                    var groupEnd = actionGroup.TranslatePoint(new Point(actionGroup.Bounds.Width, 0), toolbar)!.Value.X;
                    var appFullscreen = (Button)Field(preview, "_applicationFullscreenButton");
                    var fullscreenStart = appFullscreen.TranslatePoint(default, toolbar)!.Value.X;
                    if (Math.Abs(fullscreenStart - groupEnd - 10) > 0.5
                        || Math.Abs(appFullscreen.Bounds.Right - toolbar.Bounds.Width) > 0.5
                        || appFullscreen.Bounds.Width != 32 || appFullscreen.Bounds.Height != 32)
                        throw new InvalidOperationException(
                            "App fullscreen must sit at the right edge, 10px after Open game, as a matching 32px round button.");
                    var anchor = (Control)Field(posting, "_game");
                    var centre = anchor.TranslatePoint(new Point(0, anchor.Bounds.Height / 2), posting)!.Value.Y;
                    if (sources.Any(button => Math.Abs(button.TranslatePoint(new Point(0, button.Bounds.Height / 2), posting)!.Value.Y - centre) > 0.5))
                        throw new InvalidOperationException(
                            "Attachment buttons must stay vertically centred beside request controls.");
                    if (toolbar.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text is "Mute all" or "Unmute all" or "Full screen" or "Reload studio")
                        || toolbar.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Workspace") == false)
                        throw new InvalidOperationException(
                            "The toolbar must contain the requested folder label and no retired controls.");
                    Console.WriteLine("PASS Toolbar actions align right; retired controls removed; attachment heights match and remain centred at width " + width);
                    var activity = (Button)Field(posting, "_startActivity");
                    var dot = activity.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single(path => path.Fill == Brushes.IndianRed);
                    var icon = activity.GetVisualDescendants().OfType<Viewbox>().Single();
                    var inkInButton = dot.TranslatePoint(dot.Data!.Bounds.Center, activity)!.Value;
                    var inkInIcon = dot.TranslatePoint(dot.Data.Bounds.Center, icon)!.Value;
                    if (Math.Abs(inkInButton.Y - activity.Bounds.Height / 2) > 0.25
                        || Math.Abs(inkInIcon.X - icon.Bounds.Width / 2) > 0.25 || Math.Abs(inkInIcon.Y - icon.Bounds.Height / 2) > 0.25
                        || activity.GetVisualDescendants().OfType<TextBlock>().Single().Text != "Activity")
                        throw new InvalidOperationException(
                            "Activity recording glyph must be centred by its visible geometry and use the short label.");
                    Console.WriteLine("PASS Activity caption and actual recording-glyph centre at width " + width);
                    window.Content = null;
                    content.Child = null;
                    rows.Children.Clear();
                    window.Close();
                }
                preview.Close();
                return;
            }
            if (Array.IndexOf(args, "--tooltips") >= 0)
            {
                try
                {
                    ToolTipChecks.Run();
                }
                catch (Exception error)
                {
                    Console.WriteLine(error);
                    Environment.ExitCode = 1;
                }
                return;
            }
            if (Array.IndexOf(args, "--startup") >= 0 || Array.IndexOf(args, "--startup-sync") >= 0)
            {
                VerifyContentStartup(Array.IndexOf(args, "--startup-sync") >= 0);
                return;
            }
            if (Array.IndexOf(args, "--workspace-startup") >= 0)
            {
                VerifyWorkspaceStartup(args);
                return;
            }
            if (Array.IndexOf(args, "--background-ai") >= 0)
            {
                try
                {
                    VerifyBackgroundAi();
                }
                catch (Exception error)
                {
                    Console.WriteLine(error);
                    Environment.ExitCode = 1;
                }
                return;
            }
            if (Array.IndexOf(args, "--apply-ui") >= 0)
            {
                try
                {
                    ApplyUiChecks.Run();
                }
                catch (Exception error)
                {
                    Console.WriteLine(error);
                    Environment.ExitCode = 1;
                }
                return;
            }
            if (Array.IndexOf(args, "--apply-focus") >= 0)
            {
                ApplyFocusChecks.Run();

                return;
            }
            if (Array.IndexOf(args, "--linked-diffs") >= 0)
            {
                try
                {
                    LinkedDiffChecks.Run();
                }
                catch (Exception error)
                {
                    Console.WriteLine(error);
                    Environment.ExitCode = 1;
                }
                return;
            }
            if (Array.IndexOf(args, "--diff-validation") >= 0)
            {
                try
                {
                    // The old JS-validator/generic-file fixture is historical; validate through the native engine.
                    NativeHistoryChecks.Run();
                }
                catch (Exception error)
                {
                    Console.WriteLine(error);
                    Environment.ExitCode = 1;
                }
                return;
            }
            if (Array.IndexOf(args, "--persistence") >= 0 || Array.IndexOf(args, "--authoring-risk") >= 0)
            {
                try
                {
                    var service = Assembly.Load("GameStudio.App").GetType("GameStudio.App.EngineBridgeService")!;
                    service.GetMethod("Start")!.Invoke(null, null);

                    try
                    {
                        PersistenceChecks.Run(Array.IndexOf(args, "--authoring-risk") >= 0);
                    }
                    finally
                    {
                        service.GetMethod("Stop")!.Invoke(null, null);
                    }
                }
                catch (Exception error)
                {
                    Console.WriteLine(error);
                    Environment.ExitCode = 1;
                }
                return;
            }
            if (Array.IndexOf(args, "--activity-routing") >= 0)
                FixtureFolders.Use(Path.Combine(AppContext.BaseDirectory, "activity-routing-" + Guid.NewGuid().ToString("N")));
            var main = Create("MainWindowView");
            var providers = Create("AiBrowserTabsView", Field(main, "_postingBar"), Field(main, "_agentCatalog"));
            var folder = Path.Combine(AppContext.BaseDirectory, "switch-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            var gameFolder = Path.Combine(folder, "Workspace", "games", "Fixture");
            Directory.CreateDirectory(gameFolder);
            File.Copy(Path.Combine(Environment.CurrentDirectory, "Data", "Template", "game-template.html"), Path.Combine(gameFolder, "game.html"));
            File.Copy(Path.Combine(Environment.CurrentDirectory, "Data", "Agent", "agent-reference.txt"), Path.Combine(folder, "Data", "Agent", "agent-reference.txt"));
            var files = Create("ProjectFilesProxy", folder, true, "Fixture", true);

            try
            {
                var opening = (Task)AppAssembly.GetType("GameStudio.App.NativeProjectEngine")!
                    .GetMethod("OpenAsync")!.Invoke(null, new object[] { folder, "Fixture", CancellationToken.None })!;

                Pump(opening);
                files.GetType().GetMethod("AttachEngine")!.Invoke(files,
                    new[] { opening.GetType().GetProperty("Result")!.GetValue(opening)! });

                Set(main, "_projectFiles", files);
                Set(main, "_providers", providers);
                Set(main, "_ai", providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers)!);
                if (Array.IndexOf(args, "--activity-routing") >= 0)
                {
                    VerifyProjectAgentRecall(main, providers, files);

                    return;
                }
                ((TextBox)Field(main, "_prompt")).Text = "A ready instruction";
                Update(main);
                var changes = 0;
                foreach (Control button in ((IDictionary)Field(providers, "_buttons")).Values)
                    Observe(button);

                foreach (var field in new[]
                {
                    "_browserFullscreen",
                    "_settings"
                })
                    Observe((Control)Field(providers, field));

                Observe((Control)Field(main, "_choose"));
                var posting = Field(main, "_postingBar");
                foreach (var field in new[]
                {
                    "_game",
                    "_screenshot",
                    "_source",
                    "_project"
                })
                    Observe((Control)Field(posting, field));

                for (var index = 0; index < 5; index++)
                {
                    Set(main, "_projectOperation", true);
                    Update(main);
                    Set(main, "_projectOperation", false);
                    Update(main);
                }

                if (changes != 0)
                    throw new InvalidOperationException(
                        "A project operation temporarily disabled unrelated native controls: " + changes);

                Set(main, "_choosingFolder", true);
                Update(main);
                if (((Control)Field(main, "_choose")).IsEnabled)
                    throw new InvalidOperationException(
                        "Folder restoration reopened its picker while the workspace was still loading.");

                var repeatedChoose = (Task)main.GetType().GetMethod("ChooseFolderAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, null)!;
                if (repeatedChoose.IsCompletedSuccessfully == false)
                    throw new InvalidOperationException(
                        "A repeated folder request was not rejected immediately.");

                Set(main, "_choosingFolder", false);
                Update(main);
                Set(main, "_handoffBusy", true);
                Update(main);
                if (((Control)Field(posting, "_game")).IsEnabled)
                    throw new InvalidOperationException(
                        "An actual posting operation no longer protects its input controls.");

                Set(main, "_handoffBusy", false);
                Update(main);
                if (((Control)Field(posting, "_game")).IsEnabled == false)
                    throw new InvalidOperationException(
                        "Posting controls did not recover after the actual handoff.");

                Console.WriteLine("PASS Five project-operation cycles produce zero native enabled-state transitions; real posting remains guarded and recovers.");

                VerifyPromptMenu(gameFolder);
                VerifySendReminder();
                VerifyAgentSleep();
                VerifyProjectAgentRecall(main, providers, files);

                if (Array.IndexOf(args, "--preview") >= 0)
                    RenderPreview((Control)Field(posting, "_game"));

                void Observe(Control control)
                {
                    control.PropertyChanged += (_, change) =>
                    {
                        if (change.Property.Name == "IsEnabled")
                            changes++;
                    };
                }
            }
            finally
            {
                providers.GetType().GetMethod("CloseBrowsers")!.Invoke(providers, null);
                ((IDisposable)files).Dispose();
                Pump((Task)files.GetType().GetProperty("EngineCompletion")!.GetValue(files)!);
                if (Path.GetFullPath(folder).StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase) == false)
                    throw new Exception(
                        "Fixture cleanup escaped its directory.");

                Directory.Delete(folder, true);
            }
        }

        internal static object Create(string name, params object[] arguments)
            => Activator.CreateInstance(AppAssembly.GetType("GameStudio.App." + name)!, arguments)!;

        internal static object Field(object owner, string name)
            => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

        internal static void Set(object owner, string name, object value)
            => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(owner, value);

        private static void Update(object owner)
            => owner.GetType().GetMethod("UpdatePostControls", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, null);

        private static void VerifyPromptMenu(string folder)
        {
            var model = Create("PromptLibraryModel");
            model.GetType().GetMethod("SetGamePath")!.Invoke(model, new object[] { Path.Combine(folder, "game.html") });
            foreach (var prompt in new[] { "Older prompt", "Most recent prompt" })
                model.GetType().GetMethod("Record")!.Invoke(model, new object[] { prompt });
            var input = new TextBox();
            var history = (Control)Create("PromptHistoryView", input, model);
            var content = new Grid { RowDefinitions = new RowDefinitions("*,Auto,100"), Background = new SolidColorBrush(Color.Parse("#0B121D")) };
            Grid.SetRow(history, 1);
            Grid.SetRow(input, 2);
            content.Children.Add(history);
            content.Children.Add(input);
            var window = new Window { Width = 620, Height = 520, Position = new PixelPoint(-3000, 40), ShowActivated = false, Content = content };
            window.Show();

            try
            {
                var open = (Button)Field(history, "_open");
                open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(Task.Delay(100));
                var rows = (StackPanel)Field(history, "_items");
                var first = rows.Children.OfType<Grid>().First();
                var newest = rows.Children.OfType<Grid>().Last();
                var scroll = (ScrollViewer)Field(history, "_scroll");
                if (newest.TranslatePoint(new Point(0, newest.Bounds.Height), scroll)?.Y < scroll.Bounds.Height - 2)
                    throw new InvalidOperationException(
                        "Newest prompt is not aligned to the bottom of its popup.");
                var firstActions = first.Children.OfType<StackPanel>().Single();
                var removeRecent = (Button)firstActions.Children[0];
                var saveRecent = (Button)firstActions.Children[1];
                if (removeRecent.Bounds.Bottom > saveRecent.Bounds.Top)
                    throw new InvalidOperationException(
                        "Recent prompt X must be above its save control.");

                saveRecent.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump((Task)history.GetType().GetProperty("Completion")!.GetValue(history)!);
                if (rows.Children.OfType<Grid>().First().Children.OfType<StackPanel>().Single().Children[1] is Button)
                    throw new InvalidOperationException(
                        "Saved recent prompt still offers Save rather than a saved indicator.");
                ((Button)Field(history, "_savedOpen")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(Task.Delay(50));
                var savedRow = (Grid)((StackPanel)Field(history, "_savedItems")).Children[0];
                if (savedRow.Children.OfType<StackPanel>().Single().Children[0] is not Button delete)
                    throw new InvalidOperationException(
                        "Saved prompt has no delete button.");
                var popup = (Popup)Field(Field(history, "_savedOpen"), "_popup");
                var surface = popup.Child!;
                using (var image = new RenderTargetBitmap(new PixelSize((int)surface.Bounds.Width, (int)surface.Bounds.Height)))
                {
                    image.Render(surface);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "saved-prompt-menu.png"));
                }
                delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump((Task)history.GetType().GetProperty("Completion")!.GetValue(history)!);
                if (((ICollection)model.GetType().GetProperty("Saved")!.GetValue(model)!).Count != 0)
                    throw new InvalidOperationException(
                        "Saved prompt deletion failed.");
                ((Button)Field(history, "_open")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                rows.Children.OfType<Grid>().Last().Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (input.Text != "Most recent prompt")
                    throw new InvalidOperationException(
                        "Recent prompt click did not restore the text.");
                ((Button)rows.Children.OfType<Grid>().First().Children.OfType<StackPanel>().Single().Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump((Task)history.GetType().GetProperty("Completion")!.GetValue(history)!);
                if (((ICollection)model.GetType().GetProperty("Recent")!.GetValue(model)!).Count != 1)
                    throw new InvalidOperationException(
                        "Recent prompt X did not remove its entry.");

                history.GetType().GetMethod("RecordPost")!.Invoke(history, new object[] { "Posted and remembered" });
                Pump((Task)history.GetType().GetProperty("Completion")!.GetValue(history)!);
                if (File.ReadAllText(Path.Combine(folder, "studio", "prompts.xml")).Contains("Posted and remembered", StringComparison.Ordinal) == false)
                    throw new InvalidOperationException(
                        "Successful post was not persisted in recent history.");
                Console.WriteLine("PASS Prompt popup bottom alignment, separate Recent prompts/Saved prompts menus, save indicator, delete and recall.");
                ScrollSpacingChecks.Run();
            }
            finally
            {
                window.Close();
                File.Delete(Path.Combine(folder, "studio", "prompts.xml"));
            }
        }

        private static void VerifySendReminder()
        {
            var reminder = (Popup)Create("SendReminderView");
            var held = new TaskCompletionSource<bool>();
            var holdClock = new Stopwatch();
            reminder.GetType().GetEvent("FullyVisibleEvt")!.AddEventHandler(reminder, (Action)(() => { holdClock.Restart(); held.TrySetResult(true); }));
            reminder.GetType().GetEvent("FailedEvt")!.AddEventHandler(reminder, (Action<string>)(message => Console.WriteLine("REMINDER " + message)));
            var browser = new Border { Width = 400, Height = 260, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.DarkSlateGray };
            var input = new TextBox { Text = "Prepared prompt", Width = 320, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
            var root = new Grid();
            root.Children.Add(browser);
            root.Children.Add(input);
            root.Children.Add(reminder);
            var window = new Window { Width = 700, Height = 400, Position = new PixelPoint(-3000, 40), ShowActivated = false, Content = root };
            window.Show();

            try
            {
                input.Focus();
                var focused = window.FocusManager?.GetFocusedElement();
                reminder.GetType().GetMethod("Show")!.Invoke(reminder, new object[] { browser });
                var sizes = new System.Collections.Generic.List<double>();
                for (var sample = 0; sample < 12; sample++)
                {
                    Pump(Task.Delay(30));
                    sizes.Add(((Control)Field(reminder, "_visual")).RenderTransform!.Value.M11);
                }
                if (sizes.Min() > 0.7 || sizes.Max() < 1.03)
                    throw new InvalidOperationException(
                        "Click Send does not visibly pop and overshoot during its entrance.");
                if (reminder.IsOpen == false || ReferenceEquals(window.FocusManager?.GetFocusedElement(), focused) == false)
                    throw new InvalidOperationException(
                        "Send reminder failed to open without taking keyboard focus.");
                if (reminder.IsHitTestVisible)
                    throw new InvalidOperationException(
                        "Send reminder must not intercept the browser's input.");
                var surface = reminder.Child!;
                using (var image = new RenderTargetBitmap(new PixelSize((int)surface.Bounds.Width, (int)surface.Bounds.Height)))
                {
                    image.Render(surface);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "click-send-reminder.png"));
                }
                Pump(held.Task);
                Pump(Task.Delay((int)Math.Max(0, 1800 - holdClock.ElapsedMilliseconds)));
                if (reminder.IsOpen == false)
                    throw new InvalidOperationException(
                        "Click Send did not remain visible for 2.5 seconds after its entrance.");
                Pump((Task)reminder.GetType().GetProperty("Completion")!.GetValue(reminder)!);
                if (holdClock.ElapsedMilliseconds < 2700)
                    throw new InvalidOperationException(
                        "The full hold plus exit is shorter than the required 2.5 seconds plus animation.");
                if (reminder.IsOpen || Field(reminder, "_lifetime") != null)
                    throw new InvalidOperationException(
                        "Send reminder did not finish its exit animation and close.");
                reminder.GetType().GetMethod("Show")!.Invoke(reminder, new object[] { browser });
                reminder.GetType().GetMethod("Hide")!.Invoke(reminder, null);
                if (reminder.IsOpen || Field(reminder, "_lifetime") != null || reminder.PlacementTarget != null)
                    throw new InvalidOperationException(
                        "Send reminder retains its target or timer after cleanup.");
                Console.WriteLine("PASS Click Send visibly pops/overshoots, holds for 2.5 seconds, exits without focus capture and cancels cleanly.");
            }
            finally
            {
                reminder.GetType().GetMethod("Hide")!.Invoke(reminder, null);
                window.Close();
            }
        }

        private static void VerifyAgentSleep()
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "sleep-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            var settings = Create("AppSettings", Path.Combine(folder, "Workspace"));
            var providers = Create("AiBrowserTabsView", new Border(), Create("AgentCatalogStore", Path.Combine(folder, "Workspace")), settings);
            var id = (string)providers.GetType().GetProperty("SelectedAgentId")!.GetValue(providers)!;
            var button = (Button)((IDictionary)Field(providers, "_buttons"))[id]!;
            ((Panel)button.Parent!).Children.Remove(button);
            button.HorizontalAlignment = HorizontalAlignment.Center;
            var content = new Border { Padding = new Thickness(18), Background = new SolidColorBrush(Color.Parse("#0B121D")), Child = button };
            var window = new Window { Width = 310, Height = 100, Position = new PixelPoint(-3000, 40), ShowActivated = false, Content = content };

            window.Show();

            try
            {
                var menu = button.ContextMenu!;
                button.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
                Pump(Task.Delay(80));
                var availability = menu.ItemsSource!.OfType<MenuItem>().Single(item => item.Header?.ToString() == "Availability");
                var choices = availability.ItemsSource!.OfType<MenuItem>().ToArray();
                var hours = choices.Single(item => item.Header?.ToString() == "Hours");
                var days = choices.Single(item => item.Header?.ToString() == "Days");
                var weeks = choices.Single(item => item.Header?.ToString() == "Weeks");
                if (hours.Items.OfType<MenuItem>().Count() != 12 || days.Items.OfType<MenuItem>().Count() != 7
                    || weeks.Items.OfType<MenuItem>().Count() != 12)
                    throw new InvalidOperationException(
                        "Availability must offer separate hour, day and week ranges.");

                foreach (var group in new[] { hours, days, weeks })
                {
                    var choice = group.Items.OfType<MenuItem>().Last();
                    var before = DateTimeOffset.UtcNow;
                    choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Pump((Task)Field(providers, "_saveTask"));
                    var until = (DateTimeOffset)((IDictionary)Field(providers, "_wakeTimes"))[id]!;

                    var expected = ReferenceEquals(group, hours)
                        ? TimeSpan.FromHours(12)
                        : ReferenceEquals(group, days)
                            ? TimeSpan.FromDays(7)
                            : TimeSpan.FromDays(84);

                    if (Math.Abs((until - before - expected).TotalSeconds) > 3)
                        throw new InvalidOperationException(
                            "Availability duration accumulated instead of replacing the previous choice.");

                    var persisted = (System.Collections.Generic.IReadOnlyDictionary<string, DateTimeOffset>)settings.GetType()
                        .GetMethod("LoadAgentAvailability")!.Invoke(settings, null)!;

                    if (persisted[id] != until)
                        throw new InvalidOperationException(
                            "The selected availability duration was not saved to settings.xml.");

                    Console.WriteLine("PASS Availability replaces the wake timestamp using " + group.Header);
                }

                var awake = choices.Single(item => item.Header?.ToString() == "Wake agent");
                var entries = availability.ItemsSource!.OfType<Control>().ToArray();
                if (ReferenceEquals(entries.Last(), awake) == false || entries[^2] is not Separator || awake.Icon is not Viewbox)
                    throw new InvalidOperationException(
                        "Wake agent must remain last, below a divider, with static vector artwork.");

                var awakeIcon = (Control)awake.Icon!;
                awake.Icon = null;
                var iconPreview = new Viewbox { Width = 96, Height = 96, Child = awakeIcon };
                iconPreview.Measure(new Size(96, 96));
                iconPreview.Arrange(new Rect(0, 0, 96, 96));

                using (var image = new RenderTargetBitmap(new PixelSize(96, 96)))
                {
                    image.Render(iconPreview);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "available-agent-icon.png"));
                }

                iconPreview.Child = null;
                awake.Icon = awakeIcon;

                hours.Items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.Close();
                Pump((Task)Field(providers, "_saveTask"));
                var sleep = (Control)((IDictionary)Field(providers, "_sleepIndicators"))[id]!;
                if (sleep.IsVisible == false)
                    throw new InvalidOperationException(
                        "Sleeping agent does not show ZZ.");
                ToolTip.SetIsOpen(button, true);
                Pump(Task.Delay(50));
                var sleepTip = (ToolTip.GetTip(button) as ToolTip)?.Content as Control;
                if (sleepTip == null || ((TextBlock)Field(sleepTip, "_availability")).Text?.StartsWith("Available in ", StringComparison.Ordinal) != true
                    || ((TextBlock)Field(sleepTip, "_wake")).IsVisible == false)
                    throw new InvalidOperationException(
                        "Sleeping tooltip does not show its relative wake countdown.");
                using (var image = new RenderTargetBitmap(new PixelSize((int)content.Bounds.Width, (int)content.Bounds.Height)))
                {
                    image.Render(content);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "sleeping-agent-button.png"));
                }
                var browser = providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers)!;
                var awaiting = Array.CreateInstance(browser.GetType(), 1);
                awaiting.SetValue(browser, 0);
                providers.GetType().GetMethod("SetAwaiting")!.Invoke(providers, new object[] { awaiting });
                if (sleep.IsVisible || (bool)providers.GetType().GetMethod("CanChangeSleep", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(providers, new object[] { id })! == false)
                    throw new InvalidOperationException(
                        "Busy agent must allow availability changes while activity takes precedence over ZZ.");
                button.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
                if (menu.IsOpen == false || availability.IsEnabled == false)
                    throw new InvalidOperationException(
                        "Busy agent menu must keep Availability enabled.");
                menu.Close();
                providers.GetType().GetMethod("SetAwaiting")!.Invoke(providers, new object[] { Array.CreateInstance(browser.GetType(), 0) });
                button.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
                Pump(Task.Delay(50));
                availability.ItemsSource!.OfType<MenuItem>().First(item => item.Header?.ToString() == "Wake agent").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.Close();
                Pump((Task)Field(providers, "_saveTask"));
                if (sleep.IsVisible)
                    throw new InvalidOperationException(
                        "Wake agent did not remove ZZ.");
                providers.GetType().GetMethod("BeginSleepChange", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(providers, new object[] { id, DateTimeOffset.UtcNow.AddSeconds(-1) });
                Pump((Task)Field(providers, "_saveTask"));
                if (sleep.IsVisible)
                    throw new InvalidOperationException(
                        "An expired sleep still shows ZZ.");
                providers.GetType().GetMethod("BeginSleepChange", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(providers, new object[] { id, DateTimeOffset.UtcNow.AddMilliseconds(250) });
                Pump((Task)Field(providers, "_saveTask"));
                ((Panel)Field(providers, "_pages")).Children.Clear();
                var expiryWindow = new Window { Width = 100, Height = 100, ShowActivated = false, Position = new PixelPoint(-3000, 40), Content = providers };
                expiryWindow.Show();
                var expiryDeadline = Stopwatch.StartNew();
                while (sleep.IsVisible && expiryDeadline.ElapsedMilliseconds < 3000)
                    Pump(Task.Delay(25));
                Console.WriteLine("Sleep expiry timer: enabled=" + ((DispatcherTimer)Field(providers, "_wakeTimer")).IsEnabled + "; interval=" + ((DispatcherTimer)Field(providers, "_wakeTimer")).Interval + "; attached=" + (TopLevel.GetTopLevel((Control)providers) != null));
                if (sleep.IsVisible)
                    throw new InvalidOperationException(
                        "The active-session expiry timer did not clear ZZ.");
                expiryWindow.Content = null;
                expiryWindow.Close();
                var restarted = Create("AiBrowserTabsView", new Border(), Create("AgentCatalogStore", Path.Combine(folder, "Workspace")), settings);

                try
                {
                    var restoredSleep = (Control)((IDictionary)Field(restarted, "_sleepIndicators"))[id]!;
                    if (restoredSleep.IsVisible)
                        throw new InvalidOperationException(
                            "An expired persisted sleep shows ZZ after restart.");
                }
                finally
                {
                    restarted.GetType().GetMethod("CloseBrowsers")!.Invoke(restarted, null);
                }
                Console.WriteLine("PASS Agent sleep menu durations, ZZ rendering, busy admission, live timer expiry and expired persisted sleep.");
            }
            finally
            {
                window.Close();
                providers.GetType().GetMethod("CloseBrowsers")!.Invoke(providers, null);
                Directory.Delete(folder, true);
            }
        }

        private static void VerifyProjectAgentRecall(object main, object providers, object files)
        {
            var first = Create("ProjectSessionView", files);
            var second = Create("ProjectSessionView", files);
            var projects = (IList)Field(main, "_projects");
            projects.Add(first);
            projects.Add(second);
            Set(main, "_browserDivider", Create("StudioSplitterView", GridResizeDirection.Columns));
            var handler = main.GetType().GetMethod("OnAgentSelectionChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
            providers.GetType().GetEvent("SelectionChangedEvt")!.AddEventHandler(providers, Delegate.CreateDelegate(typeof(Action), main, handler));
            var activate = main.GetType().GetMethod("ActivateGameAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var select = providers.GetType().GetMethod("RestoreSelection")!;
            Pump((Task)activate.Invoke(main, new[] { first })!);
            var blankFrame = false;
            foreach (var project in new[] { first, second })
            {
                var layout = (Control)project.GetType().GetProperty("Layout")!.GetValue(project)!;

                layout.PropertyChanged += (_, change) =>
                {
                    if (change.Property.Name == "IsVisible" && new[] { first, second }.All(item => ((Control)item.GetType().GetProperty("Layout")!.GetValue(item)!).IsVisible == false))
                        blankFrame = true;
                };
            }
            select.Invoke(providers, new object[] { "claude" });
            var claude = providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers);
            Pump((Task)activate.Invoke(main, new[] { second })!);
            select.Invoke(providers, new object[] { "gemini" });
            Pump((Task)activate.Invoke(main, new[] { first })!);
            if (ReferenceEquals(claude, providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers)) == false)
                throw new InvalidOperationException(
                    "Project activation did not restore its retained agent browser.");
            Pump((Task)activate.Invoke(main, new[] { second })!);
            if ((string)providers.GetType().GetProperty("SelectedAgentId")!.GetValue(providers)! != "gemini")
                throw new InvalidOperationException(
                    "Other game's last selected agent was overwritten.");
            if (blankFrame)
                throw new InvalidOperationException(
                    "Project switching exposed a frame with no visible game surface.");
            ProjectAgentSelectionChecks.Run(main, providers, first, second);
            ActivityRoutingChecks.Run(main, providers, first, second);
            foreach (var project in new[] { first, second })
                ((IDisposable)project.GetType().GetProperty("Inventory")!.GetValue(project)!).Dispose();
            Console.WriteLine("PASS Each project restores its last agent and reuses the exact browser instance.");
        }

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        private static void VerifyBackgroundAi()
        {
            var profile = "BackgroundFixture-" + Guid.NewGuid().ToString("N");
            var browser = (Control)Create("BrowserView", profile);
            browser.GetType().GetMethod("ConfigureAiOrigins")!.Invoke(browser, new object[] { new Uri("https://example.invalid/"), new Uri("https://example.invalid/") });
            var window = new Window { Width = 500, Height = 350, ShowActivated = false, Content = browser };
            window.Show();

            try
            {
                Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!);
                var controller = Field(browser, "_controller");
                var core = controller.GetType().GetProperty("CoreWebView2")!.GetValue(controller)!;
                core.GetType().GetMethod("NavigateToString")!.Invoke(core, new object[] { "<html><body>Private background visibility fixture<script>window.framesRun=0; function frame(){framesRun++;requestAnimationFrame(frame)}requestAnimationFrame(frame);</script></body></html>" });
                Pump(Task.Delay(600));
                AssertVisibility("visible");
                browser.IsVisible = false;
                Pump(Task.Delay(300));
                AssertVisibility("hidden");
                browser.GetType().GetMethod("SetAgentWorking")!.Invoke(browser, new object[] { true });
                Pump(Task.Delay(300));
                var before = AssertVisibility("visible");
                Pump(Task.Delay(500));
                var after = AssertVisibility("visible");
                if (after <= before || browser.IsVisible || IsWindowVisible((IntPtr)Field(browser, "_window")))
                    throw new InvalidOperationException(
                        "Pending AI did not animate while its native host remained hidden.");

                browser.GetType().GetMethod("SetAgentWorking")!.Invoke(browser, new object[] { false });
                Pump(Task.Delay(300));
                AssertVisibility("hidden");
                browser.IsVisible = true;
                Pump(Task.Delay(200));
                AssertVisibility("visible");
                Pump((Task)browser.GetType().GetMethod("SetProjectActiveAsync")!.Invoke(browser, new object[] { false })!);
                if ((bool)controller.GetType().GetProperty("IsVisible")!.GetValue(controller)! || (bool)core.GetType().GetProperty("IsSuspended")!.GetValue(core)! == false)
                    throw new InvalidOperationException(
                        "Inactive game suspension was lost.");

                Console.WriteLine("PASS Hidden pending AI stays logically visible and animates (" + (after - before) + " frames); idle hiding and game suspension remain intact.");

                int AssertVisibility(string expected)
                {
                    var script = (Task)core.GetType().GetMethod("ExecuteScriptAsync")!.Invoke(core, new object[] { "({visibility:document.visibilityState,frames:window.framesRun})" })!;
                    Pump(script);
                    using var value = JsonDocument.Parse((string)script.GetType().GetProperty("Result")!.GetValue(script)!);
                    if (value.RootElement.GetProperty("visibility").GetString() != expected)
                        throw new InvalidOperationException(
                            "Unexpected page visibility, expected " + expected);

                    return value.RootElement.GetProperty("frames").GetInt32();
                }
            }
            finally
            {
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                window.Close();
            }
        }

        private static void VerifyContentStartup(bool baseline)
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "startup-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Data", "index.html"), "private startup fixture");
            var clock = Stopwatch.StartNew();
            var last = 0L;
            var maxGap = 0L;
            var ticks = 0;
            var pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            pulse.Tick += (_, _) => { var now = clock.ElapsedMilliseconds; maxGap = Math.Max(maxGap, now - last); last = now; ticks++; };
            pulse.Start();
            object content;
            var entry = clock.ElapsedMilliseconds;
            if (baseline)
            {
                content = Create("StudioContent", folder);
                entry = clock.ElapsedMilliseconds - entry;
            }
            else
            {
                var startup = (Task)AppAssembly.GetType("GameStudio.App.StudioContent")!.GetMethod("CreateAsync")!.Invoke(null, new object[] { folder })!;
                entry = clock.ElapsedMilliseconds - entry;
                Pump(startup);
                content = startup.GetType().GetProperty("Result")!.GetValue(startup)!;
            }
            Pump(Task.Delay(80));
            pulse.Stop();

            var label = baseline
                ? "sync baseline"
                : "async";

            Console.WriteLine("STARTUP " + label + ": elapsed=" + clock.ElapsedMilliseconds + "ms, factory-return=" + entry + "ms, UI-max-gap=" + maxGap + "ms, UI-ticks=" + ticks);
            Directory.Delete(folder, true);
            if (baseline == false && entry > 500)
                throw new InvalidOperationException(
                    "Async local content preparation blocked its UI caller.");
        }

        private static void VerifyWorkspaceStartup(string[] args)
        {
            var savePreview = Array.IndexOf(args, "--loader-preview") >= 0;
            var closeEarly = Array.IndexOf(args, "--close-during-load") >= 0;

            var background = (bool)AppAssembly.GetType("GameStudio.App.DevelopmentSwitches")!
                .GetField("RestoreGameTabsInBackground")!.GetRawConstantValue()!;

            var switchTab = args.Contains("--switch-ready") || args.Contains("--close-after-switch");

            var names = args.Contains("--five-games")
                ? new[] { "Beta", "Metroidvania", "Alpha", "Sector Zero", "Voxel Racer" }
                : new[] { "Alpha", "Beta" };

            var source = new DirectoryInfo(AppContext.BaseDirectory);
            while (File.Exists(Path.Combine(source.FullName, "GameStudio.sln")) == false)
                source = source.Parent
                    ?? throw new DirectoryNotFoundException(
                        "Source checkout missing.");

            var repo = source.FullName;
            var folder = Path.Combine(AppContext.BaseDirectory, "workspace-startup-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            File.Copy(Path.Combine(repo, "source", "GameStudio.Content", "Data", "index.html"), Path.Combine(folder, "Data", "index.html"));
            foreach (var name in names)
            {
                var project = Path.Combine(folder, "Workspace", "games", name);

                var sourceName = name switch
                {
                    "Alpha" => "Willowmere",
                    "Beta" => "Castle Town",
                    _ => name
                };

                // Independent identities exercise multi-game restore on a clean checkout.
                // History and profile scale measurements use explicitly supplied copies.
                if (FixtureFolders.SampleWorkspace is not string samples)
                {
                    var template = File.ReadAllBytes(FixtureFolders.GameFile(sourceName));
                    var fixtureWorkspace = new GameStudio.Engine.ProjectWorkspace(Path.Combine(folder, "Workspace"));
                    Pump(fixtureWorkspace.CreateAsync(name, template));
                    continue;
                }

                Directory.CreateDirectory(project);
                var original = Path.Combine(samples, "games", sourceName);
                File.Copy(Path.Combine(original, "game.html"), Path.Combine(project, "game.html"));
                foreach (var file in new[] { "state/base.html" })
                {
                    var path = Path.Combine(original, file);

                    if (File.Exists(path))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(project, file))!);
                        File.Copy(path, Path.Combine(project, file));
                    }
                }

                foreach (var directory in new[] { "state/applied", "state/redo" })
                {
                    var history = Path.Combine(original, directory);
                    var copiedHistory = Path.Combine(project, directory);
                    Directory.CreateDirectory(copiedHistory);

                    if (Directory.Exists(history))
                        foreach (var file in Directory.EnumerateFiles(history, "*.xml"))
                            File.Copy(file, Path.Combine(copiedHistory, Path.GetFileName(file)));
                }

            }

            var settings = Create("AppSettings", Path.Combine(folder, "Workspace"));

            FixtureFolders.Use(folder);
            settings.GetType().GetMethod("SaveOpenGames")!.Invoke(settings, new object[] { folder, names, "Alpha" });
            var store = Create("AgentCatalogStore", Path.Combine(folder, "Workspace"));
            var agent = Create("AgentDefinitionDto", "fixture", "Offline fixture", "https://example.invalid/icon.png", "https://example.invalid/", "Private startup test", false, "", Array.Empty<string>());
            var agents = Array.CreateInstance(agent.GetType(), 2);
            agents.SetValue(agent, 0);
            agents.SetValue(Create("AgentDefinitionDto", "second", "Second offline fixture", "https://example.invalid/icon.png", "https://example.invalid/", "Private startup test", false, "", Array.Empty<string>()), 1);
            var catalog = Create("AgentCatalogDto", agents, Array.Empty<string>());
            store.GetType().GetMethod("Save")!.Invoke(store, new[] { catalog });
            foreach (var name in names)
            {
                using var metadata = (IDisposable)Create("ProjectFilesProxy", folder, true, name, true);
                metadata.GetType().GetMethod("SaveLastAgent")!.Invoke(metadata, new object[] { name == "Alpha"
                    ? "fixture"
                    : "second" });
                metadata.GetType().GetMethod("SaveIncludeScreenshot")!.Invoke(metadata, new object[] { name != "Alpha" });
            }

            var window = (Window)Create("MainWindowView");
            Set(window, "_settings", settings);
            Set(window, "_agentCatalog", store);
            window.Position = new PixelPoint(-3000, 40);
            window.ShowActivated = false;
            var clock = Stopwatch.StartNew();
            var last = 0L;
            var maxGap = 0L;
            var ticks = 0;
            var resizedWhileLoading = false;
            var initialWidth = window.Width;
            var resizedClient = false;
            var clientWidth = 0.0;
            var stages = new System.Collections.Generic.List<string>();
            var maxGapAfterFirstTick = 0L;
            var maxGapStage = "before first tick";
            var loading = (Control)Field(window, "_loading");
            var blackout = (Border)Field(loading, "_blackout");
            var fadedBeforeReveal = false;
            var loadingText = (TextBlock)loading.GetType().GetProperty("Status")!.GetValue(loading)!;
            var progress = (ProgressBar)loading.GetType().GetProperty("Progress")!.GetValue(loading)!;
            var values = new System.Collections.Generic.List<double>();

            var workspace = (Control)Field(window, "_workspaceSurface");
            var firstLayout = false;
            var allTabsReady = false;

            // Distinguish synchronous publication from the first visible layout and deferred callbacks.
            loading.PropertyChanged += (_, change) =>
            {
                if (change.Property == Visual.IsVisibleProperty && loading.IsVisible == false)
                {
                    fadedBeforeReveal = firstLayout && blackout.Opacity == 1 && blackout.Background == Brushes.Black;
                    stages.Add(clock.ElapsedMilliseconds + "ms: Loader hidden");
                    Console.WriteLine($"REVEAL elapsed={clock.ElapsedMilliseconds} ms, background={background}");
                }
            };

            workspace.LayoutUpdated += (_, _) =>
            {
                if (firstLayout == false && workspace.IsEffectivelyVisible && workspace.Bounds.Width > 0)
                {
                    firstLayout = true;
                    stages.Add(clock.ElapsedMilliseconds + "ms: Workspace laid out");
                }
                if (firstLayout && allTabsReady == false && (bool)Field(window, "_restoringProjects") == false
                    && (bool)Field(window, "_windowClosing") == false)
                {
                    allTabsReady = true;
                    Console.WriteLine($"ALL TABS {clock.ElapsedMilliseconds} ms");
                }
            };

            progress.PropertyChanged += (_, change) =>
            {
                if (change.Property == RangeBase.ValueProperty)
                    values.Add(progress.Value);
            };

            loadingText.PropertyChanged += (_, change) =>
            {
                if (change.Property.Name == "Text")
                    stages.Add(clock.ElapsedMilliseconds + "ms: " + loadingText.Text);
            };

            var pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };

            pulse.Tick += (_, _) =>
            {
                var elapsed = clock.ElapsedMilliseconds;
                if (elapsed - last > maxGap)
                {
                    maxGap = elapsed - last;

                    maxGapStage = loadingText.Text
                          ?? "unknown";
                }
                if (ticks > 0)
                    maxGapAfterFirstTick = Math.Max(maxGapAfterFirstTick, elapsed - last);
                last = elapsed;
                ticks++;
                if (resizedWhileLoading == false && loadingText.IsEffectivelyVisible && loadingText.Bounds.Width > 0
                    && progress.IsEffectivelyVisible && progress.Bounds.Width > 0 && progress.Value > 0 && progress.Value < 100)
                {
                    clientWidth = window.ClientSize.Width;
                    window.Width += 16;
                    resizedWhileLoading = true;
                }
            };

            window.SizeChanged += (_, _) =>
            {
                if (clientWidth > 0 && loading.IsEffectivelyVisible && Math.Abs(window.ClientSize.Width - clientWidth) > 1)
                    resizedClient = true;
            };

            pulse.Start();

            try
            {
                window.Show();
                stages.Add(clock.ElapsedMilliseconds + "ms: Show returned");
                var startup = (Task)Field(window, "_startupTask");
                using var monitor = new WorkspaceInputMonitor(loading, progress, loadingText, window);
                monitor.Start();
                if (closeEarly)
                {
                    while (progress.Value < 25 && startup.IsCompleted == false && clock.Elapsed < TimeSpan.FromSeconds(30))
                        Pump(Task.Delay(10));
                    if (startup.IsCompleted || progress.Value < 25 || loading.IsEffectivelyVisible == false)
                        throw new InvalidOperationException(
                            "Failed to catch a live restore.");

                    window.Close();
                    Pump(startup, 30);
                    if (loading.IsVisible)
                        throw new InvalidOperationException(
                            "Close left the loading surface running.");

                    Console.WriteLine("PASS Close during active game restore completed.");
                    return;
                }
                if (savePreview)
                {
                    while (progress.Value < 25 && startup.IsCompleted == false && clock.Elapsed < TimeSpan.FromSeconds(30))
                        Pump(Task.Delay(20));

                    using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                    image.Render(window);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "workspace-loading.png"));
                }

                if (names.Length == 5)
                {
                    WorkspaceRestoreChecks.Exercise(window, names, background, switchTab, startup, clock, args.Contains("--tab-preview"));
                    if (args.Contains("--close-after-switch"))
                    {
                        window.Close();
                        Pump(startup, 60);
                        return;
                    }
                }

                Pump(startup, 90);
                Console.WriteLine("LOADER handover " + string.Join(" | ", stages.TakeLast(4)));
                WorkspaceRestoreChecks.VerifyReady(window, names, switchTab);
                monitor.Verify(names);
                if (resizedClient == false || ((IList)Field(window, "_projects")).Count != names.Length)
                    throw new InvalidOperationException(
                        "Client resize or game restore was incomplete.");
                if (fadedBeforeReveal == false)
                    throw new InvalidOperationException("The loader must cover the first workspace layout with its final black frame.");

                if (values.Count < 9 || values.SequenceEqual(values.OrderBy(value => value)) == false || progress.Value != 100
                    || loading.IsVisible || stages.Any(stage => stage.Contains("Alpha")) == false || background == false && stages.Any(stage => stage.Contains("Beta")) == false)
                    throw new InvalidOperationException(
                        "Startup must identify the foreground game, advance monotonically and retire the loading surface.");

                Console.WriteLine("PASS visible workspace loader and resize, milestones " + string.Join(", ", values));

                if (names.Length > 2)
                    return;

                void CheckSnapshotState(bool legacyPreference)
                {
                    var session = Field(window, "_activeProject");
                    var files = session.GetType().GetProperty("Files")!.GetValue(session)!;
                    var history = session.GetType().GetProperty("History")!.GetValue(session)!;
                    var draft = history.GetType().GetProperty("Draft")!.GetValue(history)!;
                    var attachments = (IEnumerable)draft.GetType().GetProperty("Items")!.GetValue(draft)!;
                    var camera = (ToggleButton)Field(window, "_screenshot");
                    if (camera.GetVisualRoot() != null || attachments.Cast<object>().Any())
                        throw new InvalidOperationException(
                            "Legacy camera settings must not expose the retired control or attach anything automatically.");

                    if ((bool)files.GetType().GetMethod("LoadIncludeScreenshot")!.Invoke(files, null)! != legacyPreference)
                        throw new InvalidOperationException(
                            "Startup changed the stored camera preference.");
                }

                CheckSnapshotState(false);
                var gameTabs = (Control)Field(window, "_gameTabs");

                var visibleTabs = gameTabs.GetVisualDescendants().OfType<Button>()
                    .Select(button => AutomationProperties.GetName(button))
                    .Where(name => name is "Alpha, selected" or "Beta").ToArray();

                if (visibleTabs.SequenceEqual(new[] { "Alpha, selected", "Beta" }) == false)
                    throw new InvalidOperationException(
                        "Restored background games must appear in the tab strip without first activating them.");

                Console.WriteLine("PASS Both restored game tabs are visible in saved order while the first remains selected.");
                var nativeStages = (string)window.GetType().GetProperty("StartupReport")!.GetValue(window)!;
                Console.WriteLine("NATIVE PREPARATION STAGES: " + nativeStages);
                var browserStart = nativeStages.IndexOf("active-agent-started-early=", StringComparison.Ordinal);
                var backgroundStart = nativeStages.IndexOf("project-open-start:Beta=", StringComparison.Ordinal);
                if (browserStart < 0 || backgroundStart < 0 || browserStart > backgroundStart)
                    throw new InvalidOperationException(
                        "The remembered active project and agent must be published before opening the next background game.");

                Console.WriteLine("PASS Native project access and agent startup precede later background-game preparation.");
                var activeBrowser = Field(window, "_studio");
                Pump((Task)activeBrowser.GetType().GetProperty("WhenInitialized")!.GetValue(activeBrowser)!, 30);
                var activeController = (Microsoft.Web.WebView2.Core.CoreWebView2Controller)Field(activeBrowser, "_controller");
                Console.WriteLine("CONTROLLER: " + activeController.CoreWebView2.Source + "; suspended=" + activeController.CoreWebView2.IsSuspended);
                var ready = false;
                var loadDeadline = Stopwatch.StartNew();

                while (ready == false && loadDeadline.ElapsedMilliseconds < 60000)
                {
                    var query = activeController.CoreWebView2.ExecuteScriptAsync(
                        "window.gameStudioShell?.currentProject()==='Alpha' && document.getElementById('gameModeStatus')?.textContent==='Authoring tools enabled'");

                    Pump(query, 60);
                    ready = query.Result == "true";
                    if (ready == false)
                        Pump(Task.Delay(30));
                }

                if (ready == false)
                    throw new TimeoutException(
                        "The hosted game did not confirm Editor readiness.");

                if (((IList)Field(window, "_projects")).Count != 2 || resizedWhileLoading == false || Math.Abs(window.Width - initialWidth) < 1)
                    throw new InvalidOperationException(
                        "Workspace startup did not restore both games and process UI input while loading.");

                var restored = ((IList)Field(window, "_projects")).Cast<object>().ToArray();
                if (((IDictionary)restored[0].GetType().GetProperty("AgentBrowsers")!.GetValue(restored[0])!).Count != 1
                    || ((IDictionary)restored[1].GetType().GetProperty("AgentBrowsers")!.GetValue(restored[1])!).Count != 0)
                    throw new InvalidOperationException(
                        "Startup eagerly created agent pages for inactive restored games.");

                Console.WriteLine("PASS Restored inactive games create no agent pages until selected.");
                var providers = Field(window, "_providers");
                var activate = window.GetType().GetMethod("ActivateGameAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var retained = providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers);
                var betaBrowser = restored[1].GetType().GetProperty("Browser")!.GetValue(restored[1])!;
                if (Field(betaBrowser, "_controller") != null)
                    throw new InvalidOperationException(
                        "Startup eagerly created a browser for an unvisited hidden game.");

                Console.WriteLine("PASS Restored hidden games retain native sessions without starting their game browser.");
                Pump((Task)activate.Invoke(window, new[] { restored[1] })!);
                if ((string)providers.GetType().GetProperty("SelectedAgentId")!.GetValue(providers)! != "second")
                    throw new InvalidOperationException(
                        "Startup lost Beta's persisted agent selection.");

                Pump((Task)betaBrowser.GetType().GetProperty("WhenInitialized")!.GetValue(betaBrowser)!, 30);
                var betaCore = ((Microsoft.Web.WebView2.Core.CoreWebView2Controller)Field(betaBrowser, "_controller")).CoreWebView2;
                var betaReady = false;
                var betaClock = Stopwatch.StartNew();
                while (betaReady == false && betaClock.ElapsedMilliseconds < 30000)
                {
                    var query = betaCore.ExecuteScriptAsync(
                        "window.gameStudioShell?.currentProject()==='Beta' && document.getElementById('gameModeStatus')?.textContent==='Authoring tools enabled'");

                    Pump(query);
                    betaReady = query.Result == "true";
                    if (betaReady == false)
                        Pump(Task.Delay(30));
                }
                if (betaReady == false)
                    throw new TimeoutException(
                        "The restored 3D game did not confirm Editor readiness.");

                CheckSnapshotState(true);
                Console.WriteLine("PASS Both real 2D and 3D game copies confirm Editor readiness on the private local origin.");

                Pump((Task)activate.Invoke(window, new[] { restored[0] })!);
                if ((string)providers.GetType().GetProperty("SelectedAgentId")!.GetValue(providers)! != "fixture"
                    || ReferenceEquals(retained, providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers)) == false)
                    throw new InvalidOperationException(
                        "Startup lost Alpha's persisted selection or retained browser.");

                Console.WriteLine("PASS Native startup reads different persisted agents for both games and retains them through switching.");
                CheckSnapshotState(false);
                Console.WriteLine("PASS Legacy camera preferences survive game switches without automatically attaching snapshots.");
                foreach (var startupLog in Directory.EnumerateFiles(Path.Combine(folder, "Workspace", "logs"), "log-*.txt").OrderBy(file => file).Take(64))
                {
                    var detail = File.ReadAllText(startupLog);
                    if (detail.Contains("Category: game-startup", StringComparison.Ordinal))
                        Console.WriteLine("GAME STARTUP DETAIL: " + detail.Replace("\r", "").Replace("\n", " | "));
                }

                Console.WriteLine("STARTUP STAGES: " + string.Join(" | ", stages) + "; max-gap-stage=" + maxGapStage);
                Console.WriteLine("WORKSPACE STARTUP: elapsed=" + clock.ElapsedMilliseconds + "ms, UI-max-gap=" + maxGap + "ms, post-first-tick-max-gap=" + maxGapAfterFirstTick + "ms, UI-ticks=" + ticks + ", handled-resize-while-loading=" + resizedWhileLoading);
                foreach (var project in (IList)Field(window, "_projects"))
                {
                    var browser = project.GetType().GetProperty("Browser")!.GetValue(project)!;
                    Console.WriteLine("BROWSER: " + browser.GetType().GetProperty("InitializationReport")!.GetValue(browser));
                }
            }
            finally
            {
                pulse.Stop();
                if ((bool)Field(window, "_closeReady") == false && (bool)Field(window, "_windowClosing") == false)
                    window.Close();
                var deadline = Stopwatch.StartNew();
                while ((bool)Field(window, "_closeReady") == false && deadline.ElapsedMilliseconds < 15000)
                    Pump(Task.Delay(20));

                if ((bool)Field(window, "_closeReady") == false)
                    throw new TimeoutException(
                        "Private startup window did not close cleanly.");

                var savedGames = ((IEnumerable)settings.GetType().GetMethod("LoadOpenGames")!.Invoke(settings, new object[] { folder })!).Cast<string>();
                if (savedGames.SequenceEqual(names) == false)
                    throw new InvalidOperationException(
                        "Closing the restored workspace lost an open game from settings.xml.");

                if (switchTab && (string)settings.GetType().GetMethod("LoadLastGame")!.Invoke(settings, new object[] { folder })! != "Beta")
                    throw new InvalidOperationException(
                        "The saved selection changed after a switch during restore.");

                Console.WriteLine("PASS All open games remain persisted after the restored app closes.");
                if (Path.GetFullPath(folder).StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase) == false)
                    throw new InvalidOperationException(
                        "Fixture cleanup escaped its directory.");

                FixtureFolders.Delete(folder);
            }
        }

        internal static void Pump(Task task, int seconds = 15)
        {
            var deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (task.IsCompleted == false && DateTime.UtcNow < deadline)
            {
                using var slice = new CancellationTokenSource(20);
                Dispatcher.UIThread.MainLoop(slice.Token);
            }
            if (task.IsCompleted == false)
                throw new TimeoutException(
                    "Native prompt fixture did not complete.");
            task.GetAwaiter().GetResult();
        }

        private static void RenderPreview(Control button)
        {
            ((Panel)button.Parent!).Children.Remove(button);
            button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            var content = new Border { Background = new SolidColorBrush(Color.Parse("#0B121D")), Padding = new Thickness(12), Child = button };

            var window = new Window
            {
                Width = 170,
                Height = 105,
                Position = new PixelPoint(-3000, 40),
                ShowActivated = false,
                Content = content
            };

            window.Show();
            using var pump = new CancellationTokenSource(200);
            Dispatcher.UIThread.MainLoop(pump.Token);
            using var image = new RenderTargetBitmap(new PixelSize((int)content.Bounds.Width, (int)content.Bounds.Height));
            image.Render(content);
            image.Save(Path.Combine(AppContext.BaseDirectory, "joystick-button.png"));
            window.Close();
        }
    }
}
