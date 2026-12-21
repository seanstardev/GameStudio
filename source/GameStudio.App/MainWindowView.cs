using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using GameStudio.Content;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Coordinates the open game tabs, agent surfaces and application lifetime for one Studio window.</summary>
    internal sealed class MainWindowView : Window
    {
        private readonly ApplicationBusyView _applicationCover;
        private AppSettings _settings = new(StudioRuntime.Folders.Workspace);
        private AgentCatalogStore _agentCatalog = new(StudioRuntime.Folders.Workspace);
        private readonly ErrorNoticeView _notice = new();
        private readonly DiffClipboardMonitor _clipboard = new(new WindowsClipboardTextSource());
        private string? _workspaceRoot;
        private GameRecoveryCoordinator? _recovery;
        private GameRecoveryView? _review;
        private Task _scanTask = Task.CompletedTask;
        private readonly TextBlock _folderLabel = new() { TextTrimming = TextTrimming.CharacterEllipsis };

        private const double BrowserMinimumWidth = 380;
        private PromptLayoutEnum _promptLayout = PromptLayoutEnum.Integrated;
        private readonly Button _cycleLayout = new() { Width = GameTabsView.ActionWidth, Height = 32, IsEnabled = false };
        private readonly ThemePickerView _theme = new() { IsEnabled = false };

        private Task _themeWriteTask = Task.CompletedTask;
        private readonly Grid _browsers = new();
        private readonly Grid _workspaceSurface = new() { RowDefinitions = new RowDefinitions("Auto,*"), IsVisible = false };
        private readonly LandingPageView _landing = new() { IsVisible = false };
        private CancellationTokenSource? _landingLifetime;
        private Task _landingTask = Task.CompletedTask;
        private string? _landingRoot;
        private readonly Dictionary<string, string> _demoCopies = new(StringComparer.Ordinal);
        private readonly GameTabsView _gameTabs = new();
        private readonly Grid _gamePages = new();
        private readonly Grid _sidePanels = new() { IsVisible = false };
        private readonly StudioSplitterView _panelDivider = new(GridResizeDirection.Columns) { IsVisible = false };
        private bool _panelsDocked;
        private double _panelWidth = 340;
        private readonly Grid _gameArea = new() { RowDefinitions = new RowDefinitions("Auto,*") };
        private bool _nativeGameDialogOpen;
        private readonly DispatcherTimer _workspaceDelay = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly Button _choose = StudioMenuView.WorkspaceCommand();
        private readonly Grid _toolbar;

        private readonly Border _toolbarFrame = new()
        {
            BorderBrush = StudioTheme.Brush("#2A4058"),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };

        private readonly bool _muted = true;
        private GameFullscreenView? _fullscreen;
        private GameFullscreenView? _agentFullscreen;
        private WindowState _beforeAgentFullscreen;
        private WindowState _beforeGameFullscreen;
        private WindowState _beforeApplicationFullscreen;
        private bool _applicationFullscreen;
        private readonly Button _applicationFullscreenButton = StudioIcons.RoundButton(StudioIcons.Expand, "Fullscreen app (Esc to exit)");

        private readonly Popup _applicationFullscreenHint = new()
        {
            Placement = PlacementMode.Bottom, IsLightDismissEnabled = false, IsHitTestVisible = false,
            Child = new Border
            {
                Background = StudioTheme.Brush("#142033"), BorderBrush = StudioTheme.Brush("#475569"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 9),
                Child = new TextBlock { Text = "Press Esc to exit fullscreen", Foreground = Brushes.White }
            }
        };

        private readonly DispatcherTimer _applicationFullscreenHintTimer = new() { Interval = TimeSpan.FromSeconds(3) };
        private BrowserView? _ai;
        private AiBrowserTabsView? _providers;
        private readonly HashSet<(string Binding, string Hash)> _discarded = new();
        private bool _checkingPages;
        private readonly Dictionary<string, DiffImportSession> _imports = new();
        private readonly Dictionary<string, ResourceRequestSession> _resources = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ResourceLibraryStore> _resourceLibraries = new(StringComparer.OrdinalIgnoreCase);
        private bool _resourcePreviewOpen;
        private int _resourceMenuVersion;
        private int _snapshotMenuVersion;
        private bool _snapshotPreviewOpen;
        private readonly Dictionary<string, ProjectPacketDto> _packets = new();
        private readonly List<Task> _importTasks = new();
        private SemaphoreSlim _applicationGate = new(1, 1);
        private DiffActivityModel _activities = new();
        private readonly List<ProjectSessionView> _projects = new();
        private readonly Dictionary<string, PromptLibraryModel> _promptLibraries = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ProjectSessionView> _requestOwners = new();
        private ProjectSessionView? _activeProject;
        private readonly ProjectSelectionModel _selection = new();
        private bool _projectOperation;
        private bool _restoringProjects;
        private bool _earlyAccess;
        private string[] _restoreOrder = Array.Empty<string>();
        private readonly HashSet<string> _pendingGames = new(StringComparer.OrdinalIgnoreCase);
        private bool WaitingForGame
            => _restoringProjects && _earlyAccess == false;
        private StudioSplitterView? _browserDivider;
        private Task? _projectCloseTask;
        private Task _settingsWriteTask = Task.CompletedTask;
        private Task _publishCompletion = Task.CompletedTask;
        private Task _deleteCompletion = Task.CompletedTask;
        private Task _copyGameCompletion = Task.CompletedTask;
        private NewGameSourcesModel? _newGameSources;
        private Task _startupTask = Task.CompletedTask;
        private readonly Stopwatch _startupClock = new();
        private readonly List<string> _startupStages = new();
        public string StartupReport { get; private set; } = "";
        private Task _workspaceLoadTask = Task.CompletedTask;
        private bool _choosingFolder;
        private readonly CancellationTokenSource _startupLifetime = new();
        private bool _starting;
        private readonly WorkspaceLoadingView _loading = new();
        private bool _windowClosing;
        private bool _closeReady;
        private bool _closeConfirmationPending;
        private AppLog? _log = Program.ErrorLog;
        private LogRetention? _logRetention;
        private BrowserView? _studio;
        private StudioContent? _studioContent;
        private ProjectFilesProxy? _projectFiles;

        private TextBox _prompt = new()
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Watermark = "Describe the change you want the AI to make…",
            VerticalContentAlignment = VerticalAlignment.Top
        };

        private readonly SourceContextView _sourceContext = new();
        private SourceInventoryCache? _sourceInventory;
        private int _sourceOpenVersion;
        private readonly PostingBarView _postingBar;
        private PromptHistoryView _promptHistory;

        private readonly ToggleButton _screenshot = new StudioCheckBoxUI { IsChecked = true, AlignPromptIndicator = true };

        private ProjectTransfer? _transfer;
        private bool _handoffBusy;

        private readonly TaskbarAttention _taskbarAttention;

        public MainWindowView()
        {
            _taskbarAttention = new TaskbarAttention(this);
            _applicationCover = new ApplicationBusyView(this);

            _browsers.SizeChanged += (_, _) => UpdatePanelWidthLimit();
            _sidePanels.LayoutUpdated += (_, _) => UpdatePanelOcclusion();

            _sidePanels.PropertyChanged += (_, args) =>
            {
                if (args.Property == IsVisibleProperty)
                    UpdatePanelOcclusion();
            };

            _gameArea.Children.Add(_gameTabs);
            Grid.SetRow(_gamePages, 1);
            _gameArea.Children.Add(_gamePages);
            _gameTabs.ActionRequestedEvt += HandleNativeGameActionAsync;
            _gameTabs.ReorderRequestedEvt += ReorderGameTabs;
            _clipboard.CandidatesReadyEvt += OnClipboardCandidates;
            _clipboard.DiagnosticErrorEvt += error => _ = _log?.RecordErrorAsync("clipboard-monitor", error);
            _clipboard.FailedEvt += OnClipboardFailure;

            base.Closed += (_, _) =>
            {
                _clipboard.Dispose();
                _applicationCover.Dispose();
                _landingLifetime?.Dispose();
                foreach (var project in _projects)
                {
                    project.ActivityPane.Dispose();
                    project.ResourcePane.Dispose();
                }
            };

            _promptHistory = new PromptHistoryView(_prompt);

            _postingBar = new PostingBarView(_sourceContext, _screenshot);

            _postingBar.ResourceMode.PropertyChanged += (_, args) =>
            {
                if (args.Property != ToggleButton.IsCheckedProperty || _activeProject == null)
                    return;
                var enabled = _postingBar.ResourceMode.IsChecked == true;
                _activeProject.RememberResourceMode(enabled);
                _providers?.SetResourceMode(_activeProject, enabled);
            };

            _postingBar.StartActivityRequestedEvt += async () => await StartActivityAsync();
            _postingBar.DirectAttachments.IsCheckedChanged += (_, _) => UpdatePostControls();
            _postingBar.ResourcePicker.OpenRequestedEvt += async () => await OpenResourcesAsync();
            _postingBar.ResourcePicker.PostRequestedEvt += async bundle => await AttachResourceAsync(bundle);
            _postingBar.ResourcePicker.PreviewRequestedEvt += async bundle => await ShowResourcePreviewAsync(bundle);

            _postingBar.SnapshotPicker.CaptureRequestedEvt += async () =>
            {
                if (_activeProject != null)
                    await PostSnapshotAsync(_activeProject.Id, null);
            };

            _postingBar.SnapshotPicker.OpenRequestedEvt += async () => await OpenSnapshotsAsync();
            _postingBar.SnapshotPicker.PostRequestedEvt += async (projectId, snapshot) => await PostSnapshotAsync(projectId, snapshot);
            _postingBar.SnapshotPicker.ViewRequestedEvt += async (projectId, snapshot) => await ViewSnapshotAsync(projectId, snapshot);

            _postingBar.PostRequestedEvt += async kind =>
            {
                if (kind == PostContentEnum.Project)
                {
                    var instruction = _prompt.Text
                          ?? "";

                    await HandoffProjectAsync(instruction);
                }
                else if (kind == PostContentEnum.Game && _postingBar.AttachToAgent == false)
                    _activeProject?.History.Draft.Add(PromptAttachmentDto.Game);
                else if (kind == PostContentEnum.PromptOnly)
                    await PostPlainPromptAsync();
                else
                    await PostContentAsync(kind);
            };

            base.Title = "Game Studio";
            base.Background = StudioTheme.Brush("#0B121D");
            base.Foreground = StudioTheme.Brush("#DCE7F7");
            base.FontFamily = new FontFamily("Segoe UI");
            base.FontSize = 13;
            _folderLabel.Foreground = StudioTheme.Brush("#91A5BE");
            _folderLabel.FontSize = 12;
            base.Width = 1500;
            base.Height = 900;
            base.MinWidth = 1280;
            base.MinHeight = 900;
            base.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var toolbar = StudioLayout.ApplicationToolbar();
            _toolbar = toolbar;
            _workspaceDelay.Tick += (_, _) => RefreshWorkspaceButton(delayElapsed: true);
            base.Closed += (_, _) => _workspaceDelay.Stop();

            var folderControls = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
            folderControls.Children.Add(StudioMenuView.Create(_choose, ChooseFolderAsync, _theme, _cycleLayout, () => _providers?.PromptVisible == true, () => _workspaceRoot,
                () => _activeProject, () => _ai == null
                    ? null
                    : _providers?.AgentFor(_ai), RestoreMissingDemosAsync, () => _restoringProjects
                        ? 0
                        : _recovery?.Count
                            ?? 0, () => ReviewGamesAsync(null)));
            _folderLabel.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_folderLabel, 1);
            folderControls.Children.Add(_folderLabel);
            var cycle = _cycleLayout;
            Avalonia.Automation.AutomationProperties.SetAutomationId(cycle, "CyclePromptLayout");
            UpdatePromptLayoutButton(cycle);

            cycle.Click += (_, _) =>
            {
                _promptLayout = NextPromptLayout();
                UpdatePromptLayoutButton(cycle);
                foreach (var game in _projects)
                    game.Workspace.SetLayout(_promptLayout);
                _settingsWriteTask = RememberLayoutAsync(_settingsWriteTask, _settings, _promptLayout);
            };

            _theme.SelectionChanged += async (_, _) =>
            {
                if (_theme.IsEnabled && _theme.SelectedItem is string name && name != StudioTheme.Name)
                {
                    _themeWriteTask = ChangeThemeAsync(name);

                    await _themeWriteTask;
                }
            };

            toolbar.Children.Add(folderControls);

            Grid.SetColumn(_gameTabs.Actions, 1);
            _gameTabs.Actions.VerticalAlignment = VerticalAlignment.Center;
            toolbar.Children.Add(_gameTabs.Actions);
            Grid.SetColumn(_applicationFullscreenButton, 2);
            _applicationFullscreenButton.VerticalAlignment = VerticalAlignment.Center;
            Avalonia.Automation.AutomationProperties.SetAutomationId(_applicationFullscreenButton, "NativeAppFullscreen");
            _applicationFullscreenButton.Click += (_, _) => SetApplicationFullscreen(_applicationFullscreen == false);
            toolbar.Children.Add(_applicationFullscreenButton);
            LogicalChildren.Add(_applicationFullscreenHint);
            _applicationFullscreenHintTimer.Tick += (_, _) => HideApplicationFullscreenHint();
            base.Closed += (_, _) => HideApplicationFullscreenHint();

            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            var toolbarLayers = new Grid();
            toolbarLayers.Children.Add(toolbar);
            var noticeLayer = new Canvas { ClipToBounds = true };
            noticeLayer.Children.Add(_notice);
            _notice.Bind(WidthProperty, new Binding("Bounds.Width") { Source = noticeLayer });
            _notice.Bind(HeightProperty, new Binding("Bounds.Height") { Source = noticeLayer });
            toolbarLayers.Children.Add(noticeLayer);
            _toolbarFrame.Child = toolbarLayers;
            layout.Children.Add(_toolbarFrame);
            Grid.SetRow(_browsers, 1);
            _workspaceSurface.Children.Add(_browsers);
            Grid.SetRow(_workspaceSurface, 1);
            layout.Children.Add(_workspaceSurface);
            Grid.SetRow(_landing, 1);
            layout.Children.Add(_landing);

            // Both content surfaces are hidden during restoration. The loader must remain independent.
            Grid.SetRow(_loading, 1);
            layout.Children.Add(_loading);
            _landing.RetryRequestedEvt += () => { _landingRoot = null; UpdatePostControls(); };
            base.Content = layout;
            base.Opened += (_, _) => _startupTask = StartAsync();
            base.Activated += OnWindowActivated;

            base.Deactivated += (_, _) =>
            {
                HideApplicationFullscreenHint();
                _providers?.HideTransientOverlays();
            };

            base.PropertyChanged += (_, args) =>
            {
                if (args.Property == WindowStateProperty && OperatingSystem.IsWindows()
                    && (args.NewValue is WindowState.Minimized || args.OldValue is WindowState.Minimized))
                {
                    foreach (var owned in base.OwnedWindows.ToArray())
                        OwnedWindowVisibility.SetChildrenVisible(owned, base.WindowState != WindowState.Minimized);
                }
            };

            base.Closing += OnClosing;
            _prompt.TextChanged += (_, _) => UpdatePostControls();
            _sourceContext.OpenRequestedEvt += async () => await OpenSourceContextAsync();
            _sourceContext.SourceSelectedEvt += async uid => await PostContentAsync(PostContentEnum.Source, uid);
            _sourceContext.SourceViewRequestedEvt += async uid => await ViewSourceAsync(uid);

            base.AddHandler(KeyDownEvent, (_, args) =>
            {
                if (args.Key == Key.Escape && _agentFullscreen?.IsActive == true)
                {
                    SetAgentFullscreen(false);
                    args.Handled = true;
                }
                else if (args.Key == Key.Escape && _fullscreen?.IsActive == true)
                {
                    SetGameFullscreen(false);
                    args.Handled = true;
                }
                else if (args.Key == Key.Escape && _applicationFullscreen)
                {
                    SetApplicationFullscreen(false);
                    args.Handled = true;
                }

            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

            UpdatePostControls();
        }

        private static async Task RememberLayoutAsync(Task previous, AppSettings settings, PromptLayoutEnum layout)
        {
            await previous;

            await Task.Run(() => settings.TrySavePromptLayout(layout));
        }

        private PromptLayoutEnum NextPromptLayout()
            => _promptLayout switch
            {
                PromptLayoutEnum.Classic => PromptLayoutEnum.Integrated,
                PromptLayoutEnum.Integrated => PromptLayoutEnum.Sidebar,
                _ => PromptLayoutEnum.Classic
            };

        private void UpdatePromptLayoutButton(Button button)
        {
            var divider = _promptLayout switch
            {
                PromptLayoutEnum.Classic => "M16 4 V20",
                PromptLayoutEnum.Integrated => "M3 15 H21",
                _ => "M9 4 V20"
            };

            var tip = $"Prompt layout · {_promptLayout}. Switch to {NextPromptLayout()}.";
            button.Content = StudioIcons.LabelWithColour(_promptLayout.ToString(), "M3 4 H21 V20 H3 Z " + divider, 16, 8, Brushes.LightGray);
            Avalonia.Automation.AutomationProperties.SetName(button, tip);
            ToolTip.SetTip(button, tip);
        }

        private async Task StartAsync()
        {
            _starting = true;
            _choose.IsEnabled = false;
            _loading.Begin();
            var clock = Stopwatch.StartNew();
            _startupStages.Clear();
            _startupClock.Restart();
            var previousTick = 0L;
            var maxGap = 0L;
            var pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };

            pulse.Tick += (_, _) =>
            {
                var elapsed = clock.ElapsedMilliseconds;
                maxGap = Math.Max(maxGap, elapsed - previousTick);
                previousTick = elapsed;
            };

            pulse.Start();

            try
            {
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var folder = StudioRuntime.Folders.Root;
                RecordStartupStage("session-ready");
                if (_windowClosing)
                    return;
                _workspaceLoadTask = OpenProjectAsync(folder);
                await _workspaceLoadTask;
            }
            catch (OperationCanceledException) when (_windowClosing)
            {
                // Closing during restore leaves the remembered tab list intact.
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                if (_windowClosing == false)
                    ReportStatus("Studio couldn’t open the workspace. Use Workspace to choose an accessible folder or try again.", true);
            }
            finally
            {
                pulse.Stop();
                maxGap = Math.Max(maxGap, clock.ElapsedMilliseconds - previousTick);
                RecordStartupStage("workspace-ready");
                StartupReport = string.Join("\n", _startupStages);
                _starting = false;
                _earlyAccess = false;
                UpdatePostControls();
                await _loading.HideLoaderAsync();
                if (_windowClosing == false)
                    _choose.IsEnabled = StudioRuntime.IsTestWorkspace == false;
                var log = _log;
                if (log != null)
                {
                    var browsers = string.Join("\n", _projects.Select(project => project.Name + ": " + project.Browser.InitializationReport));
                    var agent = _ai?.InitializationReport;
                    await Task.Run(() => log.TryWrite("startup", "Native workspace views restored in " + clock.ElapsedMilliseconds + " ms; maximum UI dispatch gap " + maxGap + " ms (50 ms sampling; game/history may still be loading).\n" + browsers + "\nAgent: " + agent + "\nStages:\n" + StartupReport));
                }
            }
        }

        private void RecordStartupStage(string stage)
        {
            if (_starting)
                _startupStages.Add(stage + "=" + _startupClock.ElapsedMilliseconds + " ms");
        }

        private string? WorkspaceBlockReason()
        {
            if (StudioRuntime.IsTestWorkspace)
                return "This test profile uses an isolated workspace.";
            if (_windowClosing)
                return "Game Studio is closing.";
            if (_starting || _restoringProjects)
                return "Wait for Game Studio to finish opening your games.";
            if (_choosingFolder)
                return "A workspace change is already in progress.";
            if (_handoffBusy)
                return "Wait for the upload to finish before changing workspace.";
            if (_projectOperation || _selection.IsSwitching)
                return "Wait for the game operation to finish before changing workspace.";
            if (_imports.Values.Any(session => session.IsBusy))
                return "Finish or cancel active requests before changing workspace.";
            if (_resources.Count != 0)
                return "Finish or cancel the resource request before changing workspace.";
            if (_projects.Any(project => project.StorageBusy))
                return "Wait for game storage to finish before changing workspace.";

            return null;
        }

        private void RefreshWorkspaceButton(bool delayElapsed = false)
        {
            var reason = WorkspaceBlockReason();
            if (reason != null && _choose.IsEnabled && delayElapsed == false && _starting == false && _choosingFolder == false && _windowClosing == false)
            {
                // Brief storage writes must not pulse the toolbar or restart the delay.
                if (_workspaceDelay.IsEnabled == false)
                    _workspaceDelay.Start();

                return;
            }

            _workspaceDelay.Stop();
            if (reason == null && ToolTip.GetIsOpen(_choose))
                ToolTip.SetIsOpen(_choose, false);
            if (Equals(ToolTip.GetTip(_choose), reason) == false)
                ToolTip.SetTip(_choose, reason);
            _choose.IsEnabled = reason == null;
        }

        private async Task ChooseFolderAsync()
        {
            var reason = WorkspaceBlockReason();
            if (reason != null)
            {
                if (_choose.IsEnabled && _choose.IsEffectivelyVisible && base.IsActive)
                {
                    ToolTip.SetTip(_choose, reason);
                    ToolTip.SetIsOpen(_choose, true);
                }

                return;
            }

            _choosingFolder = true;
            _choose.IsEnabled = false;

            try
            {
                var folders = await base.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Choose your Game Studio folder",
                    AllowMultiple = false
                });

                if (folders.Count == 0)
                    return;

                var folder = folders[0].TryGetLocalPath();

                if (folder == null || PortableSession.IsFullyQualified(folder) == false || Directory.Exists(folder) == false)
                    throw new DirectoryNotFoundException(
                        "Choose an existing, fully qualified Game Studio folder.");

                if (_windowClosing)
                    return;
                _workspaceLoadTask = OpenProjectAsync(folder);
                await _workspaceLoadTask;

                if (StudioRuntime.IsAuthoring == false)
                    await Task.Run(() => PortableSession.Save(AppContext.BaseDirectory, folder));
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                ReportStatus("Studio couldn’t open or remember that workspace. Check folder access and try again.", true);
            }
            finally
            {
                _choosingFolder = false;
                _earlyAccess = false;
                UpdatePostControls();
                await _loading.HideLoaderAsync();
            }
        }

        private async Task OpenProjectAsync(string folder)
        {
            var supplied = StudioRuntime.Create(folder);

            await supplied.InitializeAsync(_startupLifetime.Token);

            if (_starting)
                _loading.Report(4, "Reading settings…");

            var settings = new AppSettings(supplied.Folders.Workspace);
            var catalog = new AgentCatalogStore(supplied.Folders.Workspace);

            var (selectedTheme, selectedLayout) = await Task.Run(() =>
            {
                settings.EnsureCreated();
                catalog.LoadOrCreate();

                return (settings.LoadTheme(), settings.LoadPromptLayout());
            });

            if (StudioRuntime.SeedRecoveryTest)
                await Task.Run(() => StudioRuntime.SeedRecoveryAsync(folder, settings));

            if (_starting)
                _loading.Report(8, "Checking demos…");

            await supplied.DeliverDemosAsync(await Task.Run(settings.LoadDemoVersion),
                ReadDemoIdentity, _startupLifetime.Token);

            if (StudioRuntime.IsAuthoring == false)
                await Task.Run(() => settings.SaveDemoVersion(supplied.DemoVersion));

            await SaveOpenDraftsAsync();

            await CloseProjectAsync();
            RecordStartupStage("previous-workspace-closed");
            if (_windowClosing)
                return;

            StudioRuntime.Use(supplied);
            _settings = settings;
            _agentCatalog = catalog;
            _theme.IsEnabled = false;
            StudioTheme.Select(selectedTheme);
            _theme.SelectedItem = selectedTheme;
            _promptLayout = selectedLayout;
            UpdatePromptLayoutButton(_cycleLayout);
            _theme.IsEnabled = true;
            RecordStartupStage("theme-and-settings-ready");

            _projectCloseTask = null;
            if (_starting == false)
                _loading.Begin();

            _loading.Report(12, "Preparing local content…");
            var content = await StudioContent.CreateAsync(folder);
            RecordStartupStage("local-content-ready");
            if (_windowClosing)
                return;
            _studioContent = content;
            if (_log is { } previousLog)
                await previousLog.ErrorCompletion;

            _log = new AppLog(supplied.Folders.Workspace);
            Program.ErrorLog = _log;
            base.SetValue(PatchCodeView.LogProperty, _log);
            _logRetention = new LogRetention(supplied.Folders.Workspace);
            _transfer = new ProjectTransfer(Path.Combine(supplied.Folders.Temp, "handoff"), folder);
            _workspaceRoot = folder;
            _recovery = new GameRecoveryCoordinator(folder);
            _folderLabel.Text = new DirectoryInfo(folder).Name;
            ToolTip.SetTip(_folderLabel, folder);

            _loading.Report(16, "Setting up agents…");
            var providers = await AiBrowserTabsView.CreateAsync(_postingBar, _agentCatalog, _settings, true);
            RecordStartupStage("agent-controls-ready");
            if (_windowClosing)
            {
                providers.CloseBrowsers();
                return;
            }
            _providers = providers;
            providers.ResourceCapturedEvt += OpenCapturedResource;
            providers.ConfigureResourceCapture(await ResourceLibraryAsync());

            var providerErrorLog = _log
                  ?? Program.ErrorLog;

            providers.DiagnosticErrorEvt += error => _ = providerErrorLog.RecordErrorAsync("agent-browser", error);
            providers.FailedEvt += ShowBrowserError;

            providers.SelectionChangedEvt += OnAgentSelectionChanged;
            providers.ResourcePreferenceChangedEvt += UpdatePostControls;
            providers.UploadPreviewRequestedEvt += RefreshAgentUploadPreview;
            providers.CancelAgentActivitiesRequestedEvt += ConfirmAgentActivityCancellationAsync;
            providers.FullscreenRequestedEvt += SetAgentFullscreen;
            providers.ApplicationEscapeRequestedEvt += () => SetApplicationFullscreen(false);
            providers.SetApplicationFullscreen(_applicationFullscreen);

            _ai = providers.ActiveBrowser;
            _browsers.ColumnDefinitions = new ColumnDefinitions("*,28,*,0,0");
            _browsers.ColumnDefinitions[0].MinWidth = BrowserMinimumWidth;
            _browsers.ColumnDefinitions[2].MinWidth = BrowserMinimumWidth;
            _browsers.Children.Add(providers);
            Grid.SetColumn(_gameArea, 2);
            _browsers.Children.Add(_gameArea);
            _browserDivider = new StudioSplitterView(GridResizeDirection.Columns) { IsVisible = false };
            Grid.SetColumn(_browserDivider, 1);
            _browsers.Children.Add(_browserDivider);
            Grid.SetColumn(_panelDivider, 3);
            Grid.SetColumn(_sidePanels, 4);
            _browsers.Children.Add(_panelDivider);
            _browsers.Children.Add(_sidePanels);

            _loading.Report(20, "Finding games…");
            var restoration = await Task.Run(() => (Names: NativeWorkspaceAdapter.List(folder), Remembered: _settings.LoadOpenGames(folder), Last: _settings.LoadLastGame(folder)));
            RecordStartupStage("workspace-list-ready");
            var names = restoration.Names;
            var remembered = restoration.Remembered;
            var last = restoration.Last;

            var restore = remembered == null
                ? names.Where(name => string.Equals(name, last, StringComparison.OrdinalIgnoreCase)).Take(1).ToArray()
                : remembered.Where(name => names.Contains(name, StringComparer.OrdinalIgnoreCase)).ToArray();

            if (remembered == null && restore.Length == 0)
                restore = names.Take(1).ToArray();

            // Keep saved order independent of the preparation queue. Only the selected game moves forward.
            var progressive = DevelopmentSwitches.RestoreGameTabsInBackground && restore.Length > 1;

            _restoreOrder = restore;
            _restoringProjects = true;
            if (progressive)
                _pendingGames.UnionWith(restore);

            try
            {
                var queue = progressive
                    ? restore.OrderByDescending(name => string.Equals(name, last, StringComparison.OrdinalIgnoreCase)).ToArray()
                    : restore;

                for (var index = 0; index < queue.Length; index++)
                {
                    if (_windowClosing)
                        return;
                    var name = queue[index];
                    if (progressive == false)
                        _loading.BeginGame(index, queue.Length, name);
                    else if (_earlyAccess == false)
                        _loading.BeginGame(index, queue.Length, name, true);

                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    _startupLifetime.Token.ThrowIfCancellationRequested();
                    await OpenGameAsync(name);
                    if (_windowClosing)
                        return;
                    _pendingGames.Remove(name);
                    PublishProjectTabs();
                    if (_recovery.NeedsReview(name))
                        continue;

                    var preferred = progressive
                        ? _activeProject == null
                        : string.Equals(name, last, StringComparison.OrdinalIgnoreCase)
                            || (restore.Contains(last, StringComparer.OrdinalIgnoreCase) == false && index == 0);

                    if (preferred == false)
                        continue;

                    var ready = _projects.First(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));

                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    _startupLifetime.Token.ThrowIfCancellationRequested();
                    await ActivateGameAsync(ready);
                    RecordStartupStage("active-project-published-early");
                    _loading.ReportGame(3, "Starting agent browser…");

                    var agentStarted = _ai?.WhenInitialized
                        ?? Task.CompletedTask;

                    await agentStarted.WaitAsync(_startupLifetime.Token);
                    RecordStartupStage("active-agent-started-early");
                    if (progressive && _pendingGames.Count > 0)
                    {
                        // Let the browser's initial callbacks finish before laying out the workspace.
                        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                        _startupLifetime.Token.ThrowIfCancellationRequested();
                        await _loading.CompleteAsync(_startupLifetime.Token);
                        _earlyAccess = true;
                        UpdatePostControls();
                        await _loading.HideLoaderAsync();
                        RecordStartupStage("workspace-interactive");
                        await PrioritizeFirstGameAsync(ready.Browser, _startupLifetime.Token);
                    }
                }

                if (_projects.Count == 0)
                    await OpenGameAsync(null);

                // The user may already have switched games. Never reselect the original tab.
                if (_activeProject == null && _projects.Count > 0)
                    await ActivateGameAsync(_projects[0]);
                RecordStartupStage("active-project-published");
                if (_earlyAccess == false)
                {
                    _loading.Finish();

                    var agentReady = _ai?.WhenInitialized
                        ?? Task.CompletedTask;

                    await agentReady.WaitAsync(_startupLifetime.Token);

                    await _loading.CompleteAsync(_startupLifetime.Token);
                }
            }
            finally
            {
                var complete = _pendingGames.Count == 0;

                _restoringProjects = false;
                _pendingGames.Clear();
                _restoreOrder = Array.Empty<string>();
                if (complete)
                    RememberProjects();
                UpdatePostControls();
                PublishProjectTabs();
            }

            var blocked = _recovery.Count != 0;
            _scanTask = ScanGamesAsync(_recovery, names.Except(restore, StringComparer.OrdinalIgnoreCase));
            if (blocked)
                Dispatcher.UIThread.Post(() => _ = ReviewGamesAsync(null), DispatcherPriority.Background);
        }

        /// <summary>Let the selected game start before competing for disk and CPU with other sessions.</summary>
        private async Task PrioritizeFirstGameAsync(BrowserView browser, CancellationToken token)
        {
            if (browser.GameReady || browser.PreviewRecovery != GamePreviewRecoveryEnum.None || DevelopmentSwitches.DisableWebViewsForTesting)
                return;

            var outcome = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            void OnPreviewChanged()
            {
                if (browser.GameReady || browser.PreviewRecovery != GamePreviewRecoveryEnum.None)
                    outcome.TrySetResult();
            }

            browser.PreviewStateChangedEvt += OnPreviewChanged;

            try
            {
                // Game failures, a stalled wrapper or an offline browser must never strand the queue.
                await outcome.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
                RecordStartupStage("first-preview-outcome");
            }
            catch (TimeoutException)
            {
                RecordStartupStage("first-preview-still-loading");
            }
            finally
            {
                browser.PreviewStateChangedEvt -= OnPreviewChanged;
            }
        }

        private GameRecoveryCoordinator Recovery
            => _recovery
                ?? throw new InvalidOperationException(
                    "Choose a workspace first.");

        private async Task ScanGamesAsync(GameRecoveryCoordinator recovery, IEnumerable<string> names)
        {
            try
            {
                await foreach (var finding in recovery.ScanAsync(names, _startupLifetime.Token))
                {
                    if (_windowClosing || recovery.ScanStopped)
                        return;
                    if (_projects.Any(item => item.Name == finding.Key))
                        continue;

                    recovery.Record(finding);
                    _review?.Refresh();
                    if (_review == null && _projectOperation == false && _projects.Count == 0 && _landing.IsNamingGame == false)
                    {
                        _landingRoot = null;
                        UpdateLanding();
                    }
                }
            }
            catch (OperationCanceledException) when (_windowClosing)
            {
                return;
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("game-scan", error);
                if (recovery.ScanStopped == false && _windowClosing == false)
                    _notice.Show("Studio could not finish checking the workspace. Check your drive or sync.");
            }
        }

        private async Task OpenGameAsync(string? name)
        {
            if (name == null || _recovery is not GameRecoveryCoordinator recovery)
            {
                await OpenCheckedGameAsync(name);

                return;
            }

            if (recovery.NeedsReview(name) && _restoringProjects == false)
            {
                recovery.RequestResume(name);
                await ReviewGamesAsync(name);

                return;
            }

            try
            {
                await OpenCheckedGameAsync(name);
                recovery.Complete(name);

                return;
            }
            catch (Exception error) when (_windowClosing == false && _projects.All(item => item.Name != name))
            {
                _ = _log?.RecordErrorAsync("game-open", error, projectName: name);
                if (await recovery.ReviewFailedOpenAsync(name, _restoringProjects, _startupLifetime.Token) == false)
                    throw;
            }

            if (_restoringProjects == false)
                await ReviewGamesAsync(name);
        }

        private async Task ReviewGamesAsync(string? name)
        {
            if (_restoringProjects || _recovery is not GameRecoveryCoordinator recovery || _review != null || _windowClosing || recovery.Count == 0)
                return;

            var repaired = false;

            try
            {
                _review = new GameRecoveryView(recovery, async game =>
                {
                    if (recovery.ShouldResume(game))
                        await OpenCheckedGameAsync(game);
                    recovery.Complete(game);
                    repaired = true;
                });

                Window owner = OwnedWindows.OfType<GameDialogView>().LastOrDefault()
                    ?? (Window)this;

                await _review.ShowAsync(owner, name);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("game-recovery", error);
                _notice.Show("Game recovery could not open. Try again from the Game Studio menu.");
            }
            finally
            {
                _review = null;
                if (repaired && _projects.Count == 0 && _landing.IsNamingGame == false)
                    _landingRoot = null;
                UpdatePostControls();
            }
        }

        private async Task OpenCheckedGameAsync(string? name)
        {
            if (name == null)
            {
                UpdatePostControls();

                return;
            }

            var folder = _workspaceRoot
                ?? throw new InvalidOperationException(
                    "Choose a workspace first.");

            var content = _studioContent
                ?? throw new InvalidOperationException(
                    "The workspace content is unavailable.");

            if (name != null)
                NativeWorkspaceAdapter.ValidateName(name);

            var existing = _projects.FirstOrDefault(item => string.Equals(item.Name, name
                  ?? "", StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                await ActivateGameAsync(existing);
                return;
            }
            if (_projects.Count >= 100)
                throw new InvalidOperationException(
                    "Close a project before opening another (100 tabs maximum).");

            if (name != null)
                name = await Task.Run(() => new CheckpointStore(NativeWorkspaceAdapter.GameFolder(folder, name)).Recover());
            RecordStartupStage("project-open-start:" + name);
            var files = await Task.Run(() => new ProjectFilesProxy(folder, true, name, true));
            RecordStartupStage("project-files-ready:" + name);
            if (name != null && files.State.HasProject == false)
            {
                files.Dispose();
                throw new InvalidOperationException(
                    "The selected game is unavailable.");
            }

            var library = new PromptLibraryModel();
            if (files.State.HasProject)
            {
                if (_promptLibraries.TryGetValue(files.State.GamePath, out var retained))
                    library = retained;
                else
                    _promptLibraries.Add(files.State.GamePath, library);
            }
            GameStudio.Engine.StudioMetadataDto? metadata = null;

            try
            {
                if (files.State.HasProject)
                {
                    // Opening a local session may perform synchronous reads before its first await.
                    var engine = await Task.Run(() => NativeProjectEngine.OpenAsync(folder, files.State.Name));
                    RecordStartupStage("engine-open-ready:" + name);
                    files.AttachEngine(engine);

                    // OpenAsync already read authoritative history; BindEngine publishes that snapshot.
                    RecordStartupStage("engine-attached:" + name);
                }

                if (files.Engine != null)
                    metadata = await files.Engine.Metadata.ReadAsync();
                if (_restoringProjects)
                {
                    if (_earlyAccess == false)
                        _loading.ReportGame(1, "Preparing " + name + "…");
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    _startupLifetime.Token.ThrowIfCancellationRequested();
                }
            }
            catch
            {
                files.Dispose();

                await files.EngineCompletion;

                throw;
            }

            var project = new ProjectSessionView(files, library)
            {
                LastAgentId = metadata?.LastAgent,
                IncludeScreenshot = metadata?.IncludeScreenshot
                    ?? true,
                ResourceMode = metadata?.ResourceMode
                    ?? true
            };

            project.ResourcePane.ConfigureAgents(_agentCatalog);
            project.ResourcePane.Configure(await ResourceLibraryAsync(folder), project.Name);
            project.ResourcePane.PreviewRequestedEvt += async bundle => await ShowResourcePreviewAsync(bundle);
            project.ResourcePane.ReadFailedEvt += error => _ = _log?.RecordErrorAsync("resource-library", error);

            if (metadata != null)
                project.RestoreAgentPages(metadata);
            if (metadata?.Creation?.StartingPointResourceId is string startingPointId)
            {
                try
                {
                    var resources = await new ResourceLibraryStore(Path.Combine(folder, "Workspace")).ListAsync(project.Name, _startupLifetime.Token);
                    project.StartingPoint = resources.SingleOrDefault(resource => resource.Scope == project.Name && resource.Id == startingPointId);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    _ = _log?.RecordErrorAsync("starting-point", error, projectName: project.Name);
                }
                project.Workspace.SetCreation(files.Engine!.IsCreating, true, project.StartingPoint);
            }
            RecordStartupStage("project-controls-ready:" + name);

            var projectErrorLog = _log
                  ?? Program.ErrorLog;

            project.Inventory.DiagnosticErrorEvt += error => _ = projectErrorLog.RecordErrorAsync("source-inventory", error, projectName: project.Name);
            project.DiagnosticErrorEvt += error => _ = projectErrorLog.RecordErrorAsync("project-session", error, projectName: project.Name);

            project.SettingsFailedEvt += message =>
            {
                var log = _log;
                var projectName = project.Name;
                if (log != null)
                    _ = Task.Run(() => log.TryWrite("game-settings", message, projectName: projectName));
                ReportStatus(project.Name + ": " + message, true);
            };

            if (WaitingForGame)
                _loading.ReportGame(2, "Loading prompts for " + name + "…");

            project.History.DiagnosticErrorEvt += error => _ = projectErrorLog.RecordErrorAsync("prompt-library", error, projectName: project.Name);

            project.History.FailedEvt += message =>
            {
                _log?.TryWrite("prompt-library", message, projectName: project.Name);
                ReportStatus(message, true);
            };

            project.History.Draft.Snapshots = () => project.Files.Engine is { } engine
                ? new ProjectSnapshotStore(engine.Storage)
                : null;

            project.History.Draft.Listing = async () =>
                await (await ResourceLibraryAsync()).ListWithStatusAsync(project.Name, _startupLifetime.Token);

            await project.History.InitializeAsync();
            RecordStartupStage("prompts-ready:" + name);
            if (WaitingForGame)
                _loading.ReportGame(3, "Preparing " + name + " views…");
            if (_earlyAccess)
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            project.Browser.SetMuted(_muted);
            project.Browser.BindProjectSession(project.Id);
            project.Browser.EnableProjectBridge(files, content, project.ApplicationGate);
            project.Browser.DiagnosticErrorEvt += error => _ = projectErrorLog.RecordErrorAsync("game-browser", error, projectName: project.Name);
            project.Browser.FailedEvt += ShowBrowserError;

            project.Browser.PreviewStateChangedEvt += () =>
            {
                if (_windowClosing == false && project.Closing == false && _projects.Contains(project))
                {
                    if (project == _activeProject)
                        _postingBar.SnapshotPicker.SetCaptureAvailable(project.Browser.CanCaptureGameScreenshot);
                    PublishProjectTabs();
                }
            };

            project.Browser.SuspensionDeferredEvt += message =>
                _log?.TryWrite("suspension-deferred", message, projectName: project.Name);

            project.Browser.GameStartupChangedEvt += message =>
            {
                var log = _log;
                var nameAtEvent = project.Name;
                if (log != null)
                    _ = Task.Run(() => log.TryWrite("game-startup", message, projectName: nameAtEvent));
            };

            project.Browser.ApplicationBusyRequestedEvt += async applying =>
            {
                if (applying)
                {
                    _providers?.HideTransientOverlays();
                }

                await _applicationCover.SetBusyAsync(project.Id, project.Name, applying);

                if (applying == false)
                {
                    RefreshActivePanels();

                    if (_applicationCover.IsBusy == false)
                    {
                        await _applicationCover.Completion;

                        try
                        {
                            await Dispatcher.UIThread.InvokeAsync(UpdateLayout, DispatcherPriority.Loaded);

                            if (_applicationCover.IsBusy == false && _windowClosing == false && _nativeGameDialogOpen == false
                                && _activeProject is { Closing: false } active)
                            {
                                await active.Browser.FocusGameAsync();
                            }
                        }
                        catch (Exception error)
                        {
                            _log?.TryWriteError("apply-focus", error, projectName: _activeProject?.Name);
                        }
                    }
                }
            };

            project.Browser.StorageBusyRequestedEvt += busy =>
            {
                if (busy && project.StorageBusy == false && (project.Closing || _windowClosing))
                    return false;

                project.SetStorageBusy(busy);
                UpdatePostControls();
                return true;
            };



            string? delayNotice = null;

            project.Browser.PreviewResponsivenessChangedEvt += unresponsive =>
            {
                if (!unresponsive)
                {
                    if (delayNotice != null)
                        _notice.ClearIfShowing(delayNotice);
                    delayNotice = null;
                    return;
                }

                if (_windowClosing || project.Closing || project != _activeProject || _notice.IsVisible)
                    return;

                var agent = _providers?.SelectedProvider;

                delayNotice = _ai?.RecentlyReportedAgentStall == true && _ai == _providers?.ActiveBrowser
                    && !string.IsNullOrWhiteSpace(agent)
                    ? $"The {agent} page was slow to respond. The preview check for {project.Name} was also delayed."
                    : $"The preview check for {project.Name} is taking longer than usual. If the game stays frozen, use Stop preview.";

                ReportStatus(delayNotice, true);
            };

            project.Browser.WarningEvt += message =>
            {
                if (ReferenceEquals(project, _activeProject))
                    ReportStatus(message, true);
            };

            project.Browser.PrepareProjectRenameEvt += async () =>
            {
                await project.History.Completion;

                await project.History.Draft.Cleanup;

                await Task.Run(project.Inventory.Clear);
            };


            project.Browser.ProjectChangedEvt += () =>
            {
                foreach (var key in _promptLibraries.Where(item => ReferenceEquals(item.Value, project.Prompts)).Select(item => item.Key).ToArray())
                    _promptLibraries.Remove(key);
                var previousName = project.Name;
                project.RefreshName();
                project.RefreshSaves();
                if (previousName.Length != 0 && previousName != project.Name && _workspaceRoot is string workspace)
                    _settingsWriteTask = RememberPublishRenameAsync(_settingsWriteTask, workspace, previousName, project.Name);
                if (project.Files.State.HasProject)
                    _promptLibraries[project.Files.State.GamePath] = project.Prompts;
                PublishProjectTabs();
                RememberProjects();
                if (ReferenceEquals(project, _activeProject))
                {
                    ResetSourceContext();
                    UpdatePostControls();
                }
            };

            project.Browser.FullscreenChangedEvt += full =>
            {
                if (ReferenceEquals(project, _activeProject))
                    SetGameFullscreen(full);
            };

            project.Browser.SetApplicationFullscreen(_applicationFullscreen);

            project.Browser.ApplicationEscapeRequestedEvt += () =>
            {
                if (ReferenceEquals(project, _activeProject))
                    SetApplicationFullscreen(false);
            };

            project.Workspace.ChangedEvt += () =>
            {
                if (ReferenceEquals(project, _activeProject))
                    UpdatePostControls();
            };

            project.Workspace.StartingPointPreviewRequestedEvt += async resource => await ShowResourcePreviewAsync(resource);

            project.Activities.ResultAvailableEvt += _ =>
            {
                if (ReferenceEquals(project, _activeProject) == false)
                    project.Unread = true;
            };

            project.Activities.FaultAvailableEvt += id =>
            {
                if (project.Closing || _windowClosing)
                    return;
                if (ReferenceEquals(project, _activeProject) == false)
                    project.UnreadFaultId = id;
                _taskbarAttention.Notify();
            };


            project.HistoryPane.CheckpointsRequestedEvt += async () =>
            {
                if (project.Closing || _windowClosing)
                    return;

                string? created = null;

                try
                {
                    created = await CheckpointsView.ShowAsync(project.HistoryPane, project, _studioContent!, () => HasProjectWork(project) || HasResourceWork(project) || project.StorageBusy);
                    if (created != null && _windowClosing == false && project.Closing == false)
                        await HandleProjectTabAsync(project, "project-open", JsonSerializer.SerializeToElement(new { name = created }));
                }
                catch (Exception error)
                {
                    _ = (_log
                          ?? Program.ErrorLog)?.RecordErrorAsync("checkpoints", error, projectName: project.Name);

                    await ReadOnlyDetailsView.ShowAsync(project.HistoryPane, "Checkpoints", created == null
                            ? "Could not open checkpoints."
                            : "The new game was created, but could not be opened. It is available from Open game.",
                        new TextBlock { Text = error.Message, TextWrapping = TextWrapping.Wrap }, "CheckpointError", titleIcon: StudioIcons.Checkpoint);
                }
            };

            project.HistoryPane.DetailsRequestedEvt += async historyName =>
            {
                var engine = project.Files.Engine;
                if (engine == null || project.Closing)
                    return null;

                var detail = await engine.Session.ReadHistoryPreviewAsync(historyName);

                return project.Closing || ReferenceEquals(project, _activeProject) == false
                    || ReferenceEquals(engine, project.Files.Engine) == false
                    ? null
                    : detail;
            };

            project.HistoryPane.ChangeRequestedEvt += async (direction, names) =>
            {
                if (project.Closing || _windowClosing || project.HistoryBusy)
                    return;
                project.HistoryBusy = true;
                project.RefreshHistoryAdmission();
                UpdatePostControls();
                var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                project.HistoryCompletion = completion.Task;

                try
                {
                    await project.Browser.ChangeHistoryAsync(direction, names);
                }
                finally
                {
                    project.HistoryBusy = false;
                    // Closing needs a drain signal, not the operation's possibly failed outcome.
                    completion.TrySetResult(true);
                    project.RefreshHistoryAdmission();
                    UpdatePostControls();
                }
            };

            project.ActivityPane.ActionRequestedEvt += HandleActivityActionAsync;

            project.Activities.ChangedEvt += (rows, reveal) =>
            {
                if (project.UnreadFaultId is { } faultId
                    && rows.Any(item => item.DiffId == faultId && item.Phase is "failed" or "rejected" or "blocked" or "resource-error") == false)
                    project.UnreadFaultId = null;
                if (ReferenceEquals(project, _activeProject))
                    RefreshActivePanels();
                PublishProjectTabs();
            };

            project.Panels.DockRequestedEvt += TogglePanelDock;
            project.Panels.ExpansionChangedEvt += () => UpdatePanelPresentation(project);
            project.Panels.ChooseInitialPanel(project.Activities.Snapshot().Count > 0);
            project.Workspace.SetLayout(_promptLayout);
            // Register ownership before asynchronous cleanup, without exposing a half-bound session.
            var position = RestorePosition(project.Name);

            var next = position < 0
                ? -1
                : _projects.FindIndex(item => RestorePosition(item.Name) > position);

            if (next < 0)
                _projects.Add(project);
            else
                _projects.Insert(next, project);
            if (files.State.HasProject)
            {
                try
                {
                    await ObsoleteUpdateCleanup.RemoveAsync(files.Engine!.Storage);
                }
                catch (Exception error)
                {
                    _ = _log?.RecordErrorAsync("obsolete-pending-cleanup", error, context: "Open game");
                }
            }
            if (_panelsDocked)
                PlacePanels(project);
            _gamePages.Children.Add(project.Layout);
            project.Layout.IsVisible = false;
            await project.Browser.SetProjectActiveAsync(false);
            project.Browser.Navigate(content.IndexUri);
            RecordStartupStage("project-view-attached:" + name);
            if (_restoringProjects == false)
                await ActivateGameAsync(project);
            foreach (var empty in _projects.Where(item => item != project && item.Name.Length == 0 && HasResourceWork(item) == false).ToArray())
                await RemoveGameAsync(empty);
        }

        private async Task ActivateGameAsync(ProjectSessionView project)
        {
            if (project.Closing || _windowClosing || _projects.Contains(project) == false)
                return;

            var version = _selection.Request();
            _sourceOpenVersion++;
            _sourceContext.Reset();
            _snapshotMenuVersion++;
            _postingBar.SnapshotPicker.Reset();
            _resourceMenuVersion++;
            _postingBar.ResourcePicker.Reset();
            _providers?.HideTransientOverlays();
            UpdatePostControls();
            await _selection.EnterAsync();

            try
            {
                if (_selection.IsCurrent(version) == false || project.Closing || _windowClosing)
                    return;

                // Native project access must not wait for game-side rendering or script work.
                project.Browser.SetProjectActive(true);
                if (_selection.IsCurrent(version) == false || project.Closing || _windowClosing)
                {
                    if (ReferenceEquals(project, _activeProject) == false)
                        project.Browser.SetProjectActive(false);

                    return;
                }

                var providers = _providers
                    ?? throw new InvalidOperationException(
                        "Agent browsers are unavailable.");

                var divider = _browserDivider
                    ?? throw new InvalidOperationException(
                        "The browser divider is unavailable.");

                SetGameFullscreen(false);
                SetAgentFullscreen(false);
                // One synchronous publication. No UI action can observe half a commit.
                _activeProject = project;
                _postingBar.ResourceMode.IsChecked = project.ResourceMode;
                _studio = project.Browser;
                _projectFiles = project.Files;
                _prompt = project.Workspace.ActiveInput;
                _promptHistory = project.History;
                _activities = project.Activities;
                _sourceInventory = project.Inventory;
                _applicationGate = project.ApplicationGate;
                providers.SetPromptWorkspace(project.Workspace);
                providers.BindComposerHeight(project.Layout.RowDefinitions[2]);
                providers.BindProject(project);
                _ai = providers.ActiveBrowser;
                project.RememberAgent(providers.SelectedAgentId);

                var readyUpdate = project.Unread
                    ? project.Activities.Snapshot().FirstOrDefault(item => item.IsResource == false && item.Phase == "ready")
                    : null;

                var attentionTarget = project.UnreadFaultId
                      ?? readyUpdate?.DiffId;

                project.Unread = false;
                project.UnreadFaultId = null;
                if (attentionTarget != null)
                    project.Panels.ShowActivity(attentionTarget);
                project.Layout.ZIndex = 1;
                project.Layout.IsVisible = true;
                UpdatePanelPresentation(project);
                project.Layout.UpdateLayout();
                project.Browser.BringToFront();
                foreach (var item in _projects.Where(item => ReferenceEquals(item, project) == false).ToArray())
                {
                    item.Layout.ZIndex = 0;
                    item.Layout.IsVisible = false;
                    item.Panels.IsVisible = false;
                    item.Browser.SetProjectActive(false);
                }

                _fullscreen = new GameFullscreenView(project.Layout, project.GameFrame, new Control[]
                {
                    _toolbarFrame, _gameTabs, providers, divider, project.Divider, project.Workspace, project.Panels, _sidePanels, _panelDivider
                }, _gameArea);

                RefreshActivePanels();
                ResetSourceContext();
                PublishProjectTabs();
                RememberProjects();
            }
            finally
            {
                _selection.Complete();
                UpdatePostControls();
            }
        }

        private void TogglePanelDock()
        {
            if (HasGameUi == false && _panelsDocked == false)
                return;

            if (_windowClosing || _selection.IsSwitching || _fullscreen?.IsActive == true || _agentFullscreen?.IsActive == true)
                return;
            if (_panelsDocked)
                _panelWidth = Math.Max(260, _sidePanels.Bounds.Width);
            _panelsDocked = _panelsDocked == false;

            var columnMode = _panelsDocked && DevelopmentSwitches.OverlayRightPanels == false;

            _browsers.ColumnDefinitions[0].MinWidth = columnMode
                ? 300
                : BrowserMinimumWidth;

            _browsers.ColumnDefinitions[2].MinWidth = columnMode
                ? 300
                : BrowserMinimumWidth;

            _sidePanels.IsVisible = _panelsDocked && HasGameUi;
            _panelDivider.IsVisible = columnMode && HasGameUi;
            Grid.SetColumn(_sidePanels, DevelopmentSwitches.OverlayRightPanels
                ? 2
                : 4);
            Grid.SetColumnSpan(_sidePanels, DevelopmentSwitches.OverlayRightPanels
                ? 3
                : 1);

            _sidePanels.HorizontalAlignment = DevelopmentSwitches.OverlayRightPanels
                ? HorizontalAlignment.Right
                : HorizontalAlignment.Stretch;

            _sidePanels.Width = DevelopmentSwitches.OverlayRightPanels
                ? _panelWidth
                : double.NaN;

            _sidePanels.ZIndex = 20;
            _sidePanels.Background = StudioTheme.Brush("#0D1725");

            _browsers.ColumnDefinitions[3].Width = new GridLength(columnMode
                ? 18
                : 0);

            _browsers.ColumnDefinitions[4].Width = new GridLength(columnMode
                ? _panelWidth
                : 0);

            _browsers.ColumnDefinitions[4].MinWidth = columnMode
                ? 260
                : 0;

            UpdatePanelWidthLimit();
            foreach (var project in _projects)
                PlacePanels(project);
            RefreshActivePanels();
        }

        private void UpdatePanelOcclusion()
        {
            var overlay = DevelopmentSwitches.OverlayRightPanels && _panelsDocked && _sidePanels.IsVisible;
            if (overlay)
                _sidePanels.MaxWidth = Math.Max(1, _gameArea.Bounds.Width);
            foreach (var project in _projects)
            {
                var left = overlay && ReferenceEquals(project, _activeProject)
                    ? _sidePanels.TranslatePoint(default, project.Browser)?.X
                    : null;

                var covered = left.HasValue
                    ? Math.Clamp(project.Browser.Bounds.Width - left.Value, 0, project.Browser.Bounds.Width)
                    : 0;

                project.Browser.SetRightOcclusion(covered);
            }
        }

        private void UpdatePanelWidthLimit()
        {
            if (_browsers.ColumnDefinitions.Count < 5)
                return;

            _browsers.ColumnDefinitions[4].MaxWidth = _panelsDocked && DevelopmentSwitches.OverlayRightPanels == false
                ? Math.Max(260, _browsers.Bounds.Width - 646)
                : double.PositiveInfinity;
        }

        private void PlacePanels(ProjectSessionView project)
        {
            if (project.Panels.Parent is Panel parent)
                parent.Children.Remove(project.Panels);
            project.Panels.SetVertical(_panelsDocked);
            Grid.SetRow(project.Panels, _panelsDocked
                ? 0
                : 2);

            if (_panelsDocked)
                _sidePanels.Children.Add(project.Panels);
            else
                project.Layout.Children.Add(project.Panels);
            UpdatePanelPresentation(project);
        }

        private bool HasGameUi
            => (_earlyAccess || _starting == false && _restoringProjects == false) && _windowClosing == false
                && _activeProject is { Closing: false, Name.Length: > 0 };

        private void UpdatePanelPresentation(ProjectSessionView project)
        {
            var fullscreen = _fullscreen?.IsActive == true || _agentFullscreen?.IsActive == true;
            var visible = HasGameUi && ReferenceEquals(project, _activeProject) && fullscreen == false;
            project.Panels.IsVisible = visible;
            project.Panels.SetWorkspaceAvailable(visible);
            var collapsed = !_panelsDocked && project.Panels.IsCollapsed;
            if (!_panelsDocked)
                Grid.SetRow(project.Panels, collapsed
                    ? 3
                    : 2);
            project.Divider.IsVisible = visible && !_panelsDocked && !collapsed;
            if (fullscreen)
                return;

            Grid.SetRowSpan(project.GameFrame, collapsed || _panelsDocked || visible == false
                ? 3
                : 1);
        }

        private void OnAgentSelectionChanged()
        {
            var providers = _providers;
            if (providers == null || _selection.IsSwitching)
                return;
            _ai = providers.ActiveBrowser;
            RefreshActivePanels();
            if (_activeProject is { Closing: false } selected)
                selected.RememberAgent(providers.SelectedAgentId);
            ResetSourceContext();
            UpdatePostControls();
        }

        private async Task HandleNativeGameActionAsync(string action, string id)
        {
            if (_nativeGameDialogOpen || _windowClosing || WaitingForGame || _projectOperation
                || _restoringProjects && action is not ("select" or "stop-preview" or "retry-preview")
                || _handoffBusy && action is not ("stop-preview" or "retry-preview"))
                return;

            try
            {
                if (action == "select")
                {
                    var selected = _projects.FirstOrDefault(item => item.Id == id && item.Closing == false);
                    if (selected != null && _pendingGames.Contains(selected.Name) == false)
                    {
                        await ActivateGameAsync(selected);

                        await Dispatcher.UIThread.InvokeAsync(async () =>
                        {
                            if (ReferenceEquals(selected, _activeProject) && selected.Closing == false && _windowClosing == false)
                                await selected.Browser.FocusGameAsync();
                        }, DispatcherPriority.Loaded);
                    }

                    return;
                }
                var owner = _activeProject;
                if (owner == null && action != "new" && action != "open")
                    return;

                if (action is "stop-preview" or "retry-preview")
                {
                    var target = _projects.FirstOrDefault(project => project.Id == id && project.Closing == false && project.Files.State.HasProject);
                    if (target == null)
                        return;

                    if (action == "stop-preview")
                        await target.Browser.StopPreviewAsync();
                    else
                        await target.Browser.RetryPreviewAsync();

                    ReportStatus(action == "stop-preview"
                        ? "Preview stopped. The project remains open for changes."
                        : "Restarting the preview…");

                    return;
                }

                if (action == "close")
                {
                    await HandleProjectTabAsync(owner, "project-close", JsonSerializer.SerializeToElement(new { id }));

                    return;
                }
                _nativeGameDialogOpen = true;
                UpdatePostControls();
                if (action == "new")
                {
                    var folder = _workspaceRoot
                        ?? throw new InvalidOperationException(
                            "Choose a workspace first.");

                    var games = await Task.Run(() => NativeWorkspaceAdapter.Describe(folder));
                    var library = await Task.Run(() => new ResourceLibraryStore(Path.Combine(folder, "Workspace")));
                    var resources = await library.ListAsync("", _startupLifetime.Token);

                    var sources = new NewGameSourcesModel();
                    sources.SetOpenGames(_projects.Select(project => project.Name));
                    _newGameSources = sources;
                    var copies = new ProjectCopyStore(Path.Combine(folder, "Workspace"));

                    try
                    {
                        await GameWorkspaceDialogs.NewWithCopySourcesAsync(this,
                            async name => await HandleProjectTabAsync(owner, "project-create", JsonSerializer.SerializeToElement(new { name })),
                            games, resources, sources, copies.InspectAsync, CreateCopyAsync, library, CreatePrototypeAsync,
                            await new DemoProjectStore(Path.Combine(folder, "Workspace")).ListAsync(_startupLifetime.Token),
                            (demo, name, progress) => CreateDemoGameAsync(folder, demo, name, progress),
                            returnToLanding: _landing.IsVisible && games.Count > 0,
                            importGame: (name, game) => ImportGameAsync(folder, name, game));
                    }
                    finally
                    {
                        _newGameSources = null;
                        RefreshResourcePages();
                    }

                    async Task CreateCopyAsync(ProjectCopyRequestDto request, IProgress<string> progress)
                    {
                        var copying = CopyGameAsync(folder, request, progress);
                        _copyGameCompletion = copying.ContinueWith(_ => { }, TaskScheduler.Default);

                        await copying;
                    }
                    async Task CreatePrototypeAsync(string name, ResourceBundleDto prototype, IProgress<string> progress)
                    {
                        var creating = CreatePrototypeGameAsync(folder, name, prototype, progress);
                        _copyGameCompletion = creating.ContinueWith(_ => { }, TaskScheduler.Default);

                        await creating;
                    }
                }
                else if (action == "open")
                {
                    var folder = _workspaceRoot
                        ?? throw new InvalidOperationException(
                            "Choose a workspace first.");

                    var games = await Recovery.OpenChoicesAsync(default);
                    var openNames = _projects.Where(project => project.Closing == false).Select(project => project.Name).ToArray();
                    await GameWorkspaceDialogs.OpenAsync(this, games,
                        async name => await HandleProjectTabAsync(owner, "project-open", JsonSerializer.SerializeToElement(new { name })), openNames);
                }
                else if (action == "delete")
                {
                    if (owner == null || owner.Id != id)
                        throw new InvalidOperationException(
                            "The selected game changed. Open Delete game again.");

                    await ShowGameDeletionAsync(owner);
                }
                else if (action == "settings")
                {
                    var project = _projects.FirstOrDefault(item => item.Id == id && item.Closing == false)
                        ?? throw new InvalidOperationException(
                            "That game has already closed.");

                    if (HasProjectWork(project) || HasResourceWork(project) || project.StorageBusy)
                        throw new InvalidOperationException(
                            "Finish or cancel this game's pending work before opening its settings.");

                    await ActivateGameAsync(project);

                    await GameWorkspaceDialogs.SettingsAsync(this, project.Name, Rename, Publish, Delete, DeleteBlockReason(project),
                        project, ownerWindow => ShowUserSavesAsync(ownerWindow, project));

                    Task<bool> Delete()
                        => ShowGameDeletionAsync(project);

                    async Task Rename(string name)
                    {
                        await HandleProjectTabAsync(project, "project-rename", JsonSerializer.SerializeToElement(new { id, name }));
                    }

                    async Task<string> Publish()
                    {
                        var result = await HandleProjectTabAsync(project, "project-publish", JsonSerializer.SerializeToElement(new { id }));
                        var value = JsonSerializer.SerializeToElement(result).GetProperty("value");

                        if (value.GetProperty("published").GetBoolean() == false)
                            return "Publishing canceled.";

                        var message = "Published to " + value.GetProperty("path").GetString();
                        if (value.TryGetProperty("warning", out var warning) && warning.ValueKind == JsonValueKind.String)
                            message += " · " + warning.GetString();

                        return message;
                    }
                }
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                ReportStatus(error.Message, true);
            }
            finally
            {
                _nativeGameDialogOpen = false;
                if (_activeProject == null)
                    _landingRoot = null;
                UpdatePostControls();
            }
        }

        private static string ReadDemoIdentity(byte[] bytes)
        {
            try
            {
                return ContainerCodec.Read(new UTF8Encoding(false, true).GetString(bytes)).GameUid;
            }
            catch (PatchRejectedException error)
            {
                throw new InvalidDataException("Invalid demo game.", error);
            }
        }

        private async Task RestoreMissingDemosAsync()
        {
            if (_workspaceRoot is not string root || _choosingFolder || _windowClosing || _starting)
                return;

            try
            {
                await StudioRuntime.Create(root).RestoreMissingDemosAsync(_startupLifetime.Token);
                if (_workspaceRoot == root && _landing.IsVisible && !_landing.IsNamingGame)
                {
                    _landingRoot = null;
                    UpdateLanding();
                }
            }
            catch (OperationCanceledException) when (_startupLifetime.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                if (_workspaceRoot == root && !_windowClosing)
                    _notice.Show("Could not restore missing demos. " + error.Message);
            }
        }

        private void UpdateLanding()
        {
            var visible = _starting == false && _restoringProjects == false && _windowClosing == false
                && _selection.IsSwitching == false && _studioContent != null && _projects.Count == 0;

            // Before the first game opens the workspace choice stays above the landing overlay.
            _landing.IsVisible = visible;
            if (visible == false)
            {
                _landingLifetime?.Cancel();
                _landingRoot = null;

                return;
            }
            var root = _workspaceRoot;
            if (root == null || root == _landingRoot)
                return;

            _landingRoot = root;
            _landingLifetime?.Cancel();
            var previous = _landingTask;
            _landingLifetime?.Dispose();
            _landingLifetime = CancellationTokenSource.CreateLinkedTokenSource(_startupLifetime.Token);
            _landingTask = ShowLandingAsync(root, previous, _landingLifetime.Token);
        }

        private async Task ShowLandingAsync(string root, Task previous, CancellationToken cancellation)
        {
            try
            {
                await previous;
                cancellation.ThrowIfCancellationRequested();
                _landing.Loading();
                var games = await Recovery.OpenChoicesAsync(cancellation);
                var workspace = Path.Combine(root, "Workspace");
                var library = new ResourceLibraryStore(workspace);
                var resources = await library.ListAsync("", cancellation);
                var demos = await new DemoProjectStore(workspace).ListAsync(cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (games.Count == 0)
                {
                    var sources = new NewGameSourcesModel();
                    var copies = new ProjectCopyStore(workspace);
                    await GameWorkspaceDialogs.LandingCreationAsync(this, _landing,
                        async name => await HandleProjectTabAsync(null, "project-create", JsonSerializer.SerializeToElement(new { name })),
                        games, resources, sources, copies.InspectAsync,
                        (request, progress) => CopyGameAsync(root, request, progress), library,
                        (name, prototype, progress) => CreatePrototypeGameAsync(root, name, prototype, progress),
                        demos, (demo, name, progress) => CreateDemoGameAsync(root, demo, name, progress), cancellation,
                        (name, game) => ImportGameAsync(root, name, game));
                }
                else
                {
                    var previews = await GameWorkspaceDialogs.LoadPreviewsAsync(games);

                    try
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var list = new OpenGameListView(games, previews, Array.Empty<string>());
                        var content = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 20 };
                        var create = new Button { Content = StudioIcons.Label("New game & demos", StudioIcons.CreateGame), HorizontalAlignment = HorizontalAlignment.Stretch };
                        ActionButtonStyle.Regular(create);
                        Avalonia.Automation.AutomationProperties.SetAutomationId(create, "LandingNewGame");
                        content.Children.Add(list);
                        Grid.SetRow(create, 1);
                        content.Children.Add(create);
                        list.BusyChangedEvt += busy => create.IsEnabled = busy == false;

                        list.OpenRequestedEvt += async name =>
                        {
                            cancellation.ThrowIfCancellationRequested();
                            await HandleProjectTabAsync(null, "project-open", JsonSerializer.SerializeToElement(new { name }));
                        };

                        create.Click += async (_, _) =>
                        {
                            if (cancellation.IsCancellationRequested == false)
                                await HandleNativeGameActionAsync("new", "");
                        };

                        _landing.Present(content);
                        await Task.Delay(Timeout.Infinite, cancellation);
                    }
                    finally
                    {
                        _landing.Clear();
                        foreach (var preview in previews.Values)
                            preview.Dispose();
                    }
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("landing", error);
                if (cancellation.IsCancellationRequested == false)
                    _landing.Failed("Could not load your games. " + error.Message);
            }
        }

        private async Task CreateDemoGameAsync(string root, DemoGameDto demo, string name, IProgress<string> progress)
        {
            if (_windowClosing || _projectOperation || _handoffBusy || _selection.IsSwitching || _workspaceRoot != root || _projects.Count >= 100)
                throw new InvalidOperationException(
                    "The workspace is busy or changed. Try again shortly.");

            _projectOperation = true;
            UpdatePostControls();
            var key = root + "|" + demo.Name + "|" + demo.Hash + "|" + name;

            try
            {
                if (_demoCopies.TryGetValue(key, out var existing) == false)
                {
                    existing = name;

                    try
                    {
                        await new DemoProjectStore(Path.Combine(root, "Workspace"))
                            .CreateAsync(demo, existing, progress, _startupLifetime.Token);
                    }
                    catch (WorkspaceMutationException warning) when (warning.Result.Outcome == MutationOutcomeEnum.CommittedWithWarning)
                    {
                        _ = _log?.RecordErrorAsync("demo-copy", warning, projectName: existing);
                    }
                    _demoCopies[key] = existing;
                }
                if (_windowClosing == false)
                {
                    await OpenGameAsync(existing);
                    _demoCopies.Remove(key);
                }
            }
            finally
            {
                _projectOperation = false;
                UpdatePostControls();
            }
        }

        private async Task CopyGameAsync(string root, ProjectCopyRequestDto request, IProgress<string> progress)
        {
            if (_windowClosing || _projectOperation || _handoffBusy || _selection.IsSwitching || _workspaceRoot != root)
                throw new InvalidOperationException(
                    "The workspace is busy or changed. Try again shortly.");
            if (_projects.Any(project => string.Equals(project.Name, request.Source.Name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException(
                    "Close the base game first to use it as a starting point.");
            if (_projects.Count >= 100)
                throw new InvalidOperationException(
                    "Close a project before creating another (100 tabs maximum).");
            _projectOperation = true;
            UpdatePostControls();

            try
            {
                try
                {
                    await new ProjectCopyStore(Path.Combine(root, "Workspace")).CreateAsync(request, progress, _startupLifetime.Token);
                }
                catch (WorkspaceMutationException warning) when (warning.Result.Outcome == MutationOutcomeEnum.CommittedWithWarning)
                {
                    _ = _log?.RecordErrorAsync("copy-game", warning, projectName: request.Name);
                    ReportStatus("The new game was created, but cleanup reported a warning.");
                }
                if (_windowClosing == false)
                {
                    try
                    {
                        await OpenGameAsync(request.Name);
                    }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException(
                            "The game was created, but could not be opened. Use Open game to open it. " + error.Message, error);
                    }
                }
            }
            finally
            {
                _projectOperation = false;
                UpdatePostControls();
            }
        }

        private async Task ImportGameAsync(string root, string name, PublishedGameImport game)
        {
            var importing = CreateAndOpenGameAsync(root, name, () =>
                game.CreateAsync(Path.Combine(root, "Workspace"), name, _startupLifetime.Token));

            _copyGameCompletion = importing.ContinueWith(_ => { }, TaskScheduler.Default);

            await importing;
        }

        private Task CreatePrototypeGameAsync(string root, string name, ResourceBundleDto prototype, IProgress<string> progress)
            => CreateAndOpenGameAsync(root, name, async () =>
            {
                var template = await Task.Run(() => StudioRuntime.Create(root).ReadBytes("Template/game-template.html"));
                await new ProjectCreationStore(Path.Combine(root, "Workspace")).CreateAsync(name, template, prototype, progress, _startupLifetime.Token);
            });

        private async Task CreateAndOpenGameAsync(string root, string name, Func<Task> create)
        {
            if (_windowClosing || _projectOperation || _handoffBusy || _selection.IsSwitching || _workspaceRoot != root || _projects.Count >= 100)
                throw new InvalidOperationException(
                    "The workspace is busy or changed. Try again shortly.");
            _projectOperation = true;
            UpdatePostControls();

            try
            {
                try
                {
                    await create();
                }
                catch (WorkspaceMutationException warning) when (warning.Result.Outcome == MutationOutcomeEnum.CommittedWithWarning)
                {
                    _ = _log?.RecordErrorAsync("create-game", warning, projectName: name);
                    ReportStatus("The game was created, but cleanup reported a warning.");
                }
                if (_windowClosing == false)
                {
                    try
                    {
                        await OpenGameAsync(name);
                    }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException(
                            "The game was created but could not open. Use Open game. " + error.Message, error);
                    }
                }
            }
            finally
            {
                _projectOperation = false;
                UpdatePostControls();
            }
        }

        private async Task<object> HandleProjectTabAsync(ProjectSessionView? owner, string action, JsonElement options)
        {
            if (action == "project-open" && _restoringProjects == false && _handoffBusy == false && _windowClosing == false
                && (_projectOperation == false || _selection.IsSwitching))
            {
                var name = options.GetProperty("name").GetString();

                var existing = _projects.FirstOrDefault(project => project.Closing == false
                    && string.Equals(project.Name, name, StringComparison.OrdinalIgnoreCase));

                if (existing != null)
                {
                    await ActivateGameAsync(existing);

                    return new { ok = true };
                }
            }
            if (_restoringProjects || _projectOperation || _selection.IsSwitching || _handoffBusy || _windowClosing)
                throw new InvalidOperationException(
                    "A short project operation is running. Try again shortly.");
            _projectOperation = true;
            UpdatePostControls();

            try
            {
                if (action == "project-rename")
                {
                    var id = options.GetProperty("id").GetString();

                    var project = _projects.FirstOrDefault(item => item.Id == id && item.Closing == false)
                        ?? throw new InvalidOperationException(
                            "That game has already closed.");

                    if (HasProjectWork(project) || HasResourceWork(project) || project.StorageBusy)
                        throw new InvalidOperationException(
                            "Finish this game's pending work before renaming it.");

                    var name = options.GetProperty("name").GetString()
                          ?? "";

                    NativeWorkspaceAdapter.ValidateName(name);
                    await project.Browser.RenameProjectAsync(name);
                }
                else if (action == "project-publish")
                {
                    var id = options.GetProperty("id").GetString();

                    var project = _projects.FirstOrDefault(item => item.Id == id && item.Closing == false)
                        ?? throw new InvalidOperationException(
                            "That project tab has already closed.");

                    if (HasProjectWork(project) || HasResourceWork(project) || project.StorageBusy)
                        throw new InvalidOperationException(
                            "Finish or cancel this project's pending tasks and wait for its current commit before opening game settings.");

                    if (action == "project-publish")
                    {
                        if (ReferenceEquals(owner, project) == false)
                            throw new InvalidOperationException(
                                "The game settings changed. Open its settings again.");

                        var publishing = PublishGameAsync(project);
                        // The request reports errors; shutdown only waits for completion.
                        _publishCompletion = publishing.ContinueWith(_ => { }, TaskScheduler.Default);

                        return await publishing;
                    }
                }
                else if (action == "project-close")
                {
                    var id = options.GetProperty("id").GetString();
                    var project = _projects.FirstOrDefault(item => item.Id == id);
                    if (project == null)
                        throw new InvalidOperationException(
                            "That project tab has already closed.");
                    if (HasProjectWork(project) || HasResourceWork(project) || project.Activities.ActiveCount > 0)
                    {
                        if (await ConfirmCloseAsync(project.Name) == false)
                            return new { ok = true };
                    }
                    await RemoveGameAsync(project);

                    if (_projects.Count == 0)
                        await OpenGameAsync(null);
                }
                else
                {
                    var name = options.GetProperty("name").GetString()
                          ?? "";

                    NativeWorkspaceAdapter.ValidateName(name);

                    var folder = _workspaceRoot
                        ?? throw new InvalidOperationException(
                            "Choose a workspace first.");

                    if (action == "project-create")
                    {
                        if (_projects.Count >= 100)
                            throw new InvalidOperationException(
                                "Close a project before creating another (100 tabs maximum).");
                        await Task.Run(() => NativeWorkspaceAdapter.Create(folder, name));
                    }
                    else if ((await Task.Run(() => NativeWorkspaceAdapter.List(folder))).Contains(name, StringComparer.OrdinalIgnoreCase) == false)
                        throw new InvalidOperationException(
                            "The selected game is unavailable.");

                    await OpenGameAsync(name);
                }
                return new { ok = true };
            }
            finally
            {
                _projectOperation = false;
                UpdatePostControls();
            }
        }

        private async Task<object> PublishGameAsync(ProjectSessionView project)
        {
            var name = project.Name;

            var workspace = _workspaceRoot
                ?? throw new InvalidOperationException(
                    "Choose a Game Studio folder first.");

            await _settingsWriteTask;
            var folder = await Task.Run(() => _settings.LoadPublishFolder(workspace, name));
            var dialog = base.OwnedWindows.OfType<GameDialogView>().LastOrDefault(item => item.IsVisible);

            var picker = dialog?.StorageProvider
                  ?? base.StorageProvider;

            using var file = await GamePublishDialog.ShowAsync(picker, name, folder);
            if (file == null)
                return new { ok = true, value = new { published = false } };

            var destination = file.TryGetLocalPath()
                ?? throw new InvalidOperationException(
                    "Choose a local file location for this HTML export.");

            if (project.Closing || _windowClosing)
                throw new InvalidOperationException(
                    "The game is closing; no export was written.");

            var source = await Task.Run(project.Files.CaptureSource);
            await Task.Run(() => GamePublisher.Write(workspace, source, destination));
            string? warning = null;

            try
            {
                var directory = Path.GetDirectoryName(destination)
                    ?? throw new InvalidOperationException(
                        "The export folder is unavailable.");

                await Task.Run(() => _settings.SavePublishFolder(workspace, name, directory));
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                warning = "Published, but the export folder could not be remembered.";
                _log?.TryWrite("publish-settings", error.Message, projectName: name);
            }
            _log?.TryWrite("publish", "Standalone HTML export completed.", projectName: name);

            return new { ok = true, value = new { published = true, path = destination, warning } };
        }

        private async Task RememberPublishRenameAsync(Task previous, string workspace, string oldName, string newName)
        {
            await previous;

            try
            {
                await Task.Run(() => _settings.RenamePublishGame(workspace, oldName, newName));
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                _log?.TryWrite("settings", "Could not remember the renamed game's publish folder: " + error.Message);
            }
        }

        private async Task<bool> ShowGameDeletionAsync(ProjectSessionView owner)
        {
            if (ReferenceEquals(owner, _activeProject) == false || DeleteBlockReason(owner) != null)
                throw new InvalidOperationException(
                    "Finish this game's pending work before deleting it.");

            var root = _workspaceRoot
                  ?? throw new InvalidOperationException(
                      "Choose a workspace first.");

            var target = await Task.Run(() => NativeWorkspaceAdapter.DescribeDeletion(root, owner.Name));

            await GameDeleteDialog.ShowAsync(this, target, RecycleAsync, PermanentlyDeleteAsync);

            return owner.Closing;

            Task RecycleAsync(IProgress<string> progress)
                => DeleteConfirmedAsync(progress, false);

            Task PermanentlyDeleteAsync(IProgress<string> progress)
                => DeleteConfirmedAsync(progress, true);

            async Task DeleteConfirmedAsync(IProgress<string> progress, bool permanently)
            {
                var deleting = DeleteGameAsync(owner, root, target, progress, permanently);
                _deleteCompletion = deleting.ContinueWith(_ => { }, TaskScheduler.Default);
                await deleting;
            }
        }

        private Task ShowUserSavesAsync(Window owner, ProjectSessionView project)
            => UserSavesView.ShowAsync(owner, project, () => project.Closing || project.HistoryBusy || project.StorageBusy
                || HasProjectWork(project) || HasResourceWork(project));

        private string? DeleteBlockReason(ProjectSessionView? project)
        {
            if (project == null || project.Closing || project.Files.State.HasProject == false)
                return "Open a game to delete it.";
            if (HasProjectWork(project) || HasResourceWork(project) || project.Activities.ActiveCount > 0)
                return "Finish or cancel this game's running and pending activities before deleting it.";
            if (project.StorageBusy || project.HistoryBusy || project.Prompts.IsBusy || _publishCompletion.IsCompleted == false)
                return "Wait for saving, publishing or the checkpoint operation to finish before deleting this game.";

            return null;
        }

        private async Task DeleteGameAsync(ProjectSessionView project, string root, ProjectDeletionInfoDto target, IProgress<string> progress, bool permanently = false)
        {
            var closedForRetry = permanently && project.Closing && _projects.Contains(project) == false;

            var reason = closedForRetry
                ? null
                : DeleteBlockReason(project);

            if (reason != null || _windowClosing || _projectOperation || _selection.IsSwitching
                || (closedForRetry == false && ReferenceEquals(project, _activeProject) == false)
                || (closedForRetry && _projects.Any(item => string.Equals(item.Name, target.Name, StringComparison.OrdinalIgnoreCase)))
                || _workspaceRoot != root || project.Name != target.Name)
                throw new InvalidOperationException(reason
                    ?? "The selected game or workspace changed. Open Delete game again.");
            _projectOperation = true;
            UpdatePostControls();
            var removed = false;
            var attempted = false;

            try
            {
                progress.Report("Closing game and releasing files…");
                if (closedForRetry == false)
                    await RemoveGameAsync(project);
                progress.Report(permanently
                    ? "Permanently deleting game…"
                    : "Moving game to " + GameDeleteDialog.TrashName + "…");

                try
                {
                    attempted = true;
                    if (permanently)
                        await NativeWorkspaceAdapter.DeletePermanentlyAsync(root, target);
                    else
                        await NativeWorkspaceAdapter.DeleteAsync(root, target);
                    removed = true;
                }
                catch (WorkspaceMutationException warning) when (warning.Result.Outcome == MutationOutcomeEnum.CommittedWithWarning)
                {
                    removed = true;
                    _ = _log?.RecordErrorAsync("delete-game", warning, projectName: target.Name);
                    ReportStatus(permanently
                        ? "The game folder was permanently deleted, but cleanup reported a warning."
                        : "The game folder was removed, but the system reported a warning. Check the system Trash before restoring it.", true);
                }
                foreach (var key in _promptLibraries.Where(item => ReferenceEquals(item.Value, project.Prompts)).Select(item => item.Key).ToArray())
                    _promptLibraries.Remove(key);
                progress.Report("Updating game list…");
                await _settingsWriteTask;

                await Task.Run(() => _settings.ForgetGame(root, target.Name));
                RememberProjects();
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("delete-game", error, projectName: target.Name);

                var message = removed
                    ? "The game folder was removed, but Studio could not finish updating its settings. " + error.Message
                    : permanently
                        ? "Permanent deletion could not be confirmed. Some files may already have been deleted. " + error.Message
                        : "Could not move the complete game to " + GameDeleteDialog.TrashName + ". " + error.Message;

                if (permanently == false && removed == false && attempted
                    && error is WorkspaceMutationException mutationFailure
                    && mutationFailure.Result.Outcome == MutationOutcomeEnum.RecoveryRequired)
                {
                    var canDeletePermanently = false;

                    try
                    {
                        var current = await Task.Run(() => NativeWorkspaceAdapter.DescribeDeletion(root, target.Name));
                        canDeletePermanently = current.SourceHash == target.SourceHash && current.CheckpointCount == target.CheckpointCount;
                    }
                    catch (Exception probe)
                    {
                        _ = _log?.RecordErrorAsync("delete-game-fallback-check", probe, projectName: target.Name);
                    }
                    if (canDeletePermanently)
                        throw new GameRecycleFailedException(message, error);
                }
                throw new InvalidOperationException(message, error);
            }
            finally
            {
                try
                {
                    if (_projects.Count == 0 && _windowClosing == false)
                        await OpenGameAsync(null);
                }
                finally
                {
                    _projectOperation = false;
                    UpdatePostControls();
                }
            }
        }

        private Task<bool> ConfirmCloseAsync(string name)
        {
            return ProjectCloseDialog.ShowAsync(this, name);
        }

        private async Task SaveOpenDraftsAsync()
        {
            var projects = _projects.Where(project => project.Closing == false && project.Files.State.HasProject).ToArray();

            try
            {
                await Task.WhenAll(projects.Select(SaveGameDraftAsync));
            }
            catch
            {
                foreach (var project in projects)
                    project.Workspace.IsEnabled = true;

                throw;
            }
        }

        private static async Task SaveGameDraftAsync(ProjectSessionView project)
        {
            project.Workspace.IsEnabled = false;

            try
            {
                await project.History.SaveUnfinishedAsync();
            }
            catch (Exception error)
            {
                project.Workspace.IsEnabled = true;

                throw new IOException("Could not save the prompt draft for " + project.Name + ". The game is still open. " + error.Message, error);
            }
        }

        private async Task RemoveGameAsync(ProjectSessionView project)
        {
            if (project.Files.State.HasProject)
                await SaveGameDraftAsync(project);
            project.Closing = true;
            project.ResourcePane.Dispose();

            await project.ResourcePane.Completion;

            await DrainResourceCapturesAsync(project);

            await _selection.WhenIdle;

            await project.SettingsCompletion;

            await _publishCompletion;

            await project.StorageCompletion;

            await project.HistoryCompletion;

            foreach (var resource in _resources.Values.Where(request => ReferenceEquals(request.Owner, project)).ToArray())
            {
                _resources.Remove(resource.Id);
                await resource.DisposeAsync();
            }
            project.History.Reset();
            await project.History.Completion;

            await project.History.Draft.Cleanup;
            if (ReferenceEquals(project, _activeProject))
            {
                SetGameFullscreen(false);
                SetAgentFullscreen(false);
            }
            foreach (var item in _requestOwners.Where(item => ReferenceEquals(item.Value, project)).ToArray())
            {
                if (_imports.TryGetValue(item.Key, out var request))
                    request.Cancel();
            }
            // A request already committing owns this gate until its journal is complete.
            await Task.WhenAll(project.ImportTasks);

            await project.ApplicationGate.WaitAsync();
            project.ApplicationGate.Release();
            _providers?.ForgetProject(project);
            project.Browser.CloseBrowser();
            _sidePanels.Children.Remove(project.Panels);
            _gamePages.Children.Remove(project.Layout);
            _projects.Remove(project);
            foreach (var item in _requestOwners.Where(item => ReferenceEquals(item.Value, project)).ToArray())
            {
                if (_imports.Remove(item.Key, out var request))
                    request.Dispose();
                _packets.Remove(item.Key);
                _requestOwners.Remove(item.Key);
            }
            project.ActivityPane.Dispose();

            await Task.Run(() =>
            {
                project.Inventory.Dispose();
                project.Files.Dispose();
            });

            await project.Files.EngineCompletion;

            project.History.Reset();
            project.ImportTasks.Clear();
            project.Requests.Clear();
            project.ListenerCleanup.Clear();
            _importTasks.RemoveAll(task => task.IsCompleted);
            if (ReferenceEquals(project, _activeProject))
            {
                _activeProject = null;
                _studio = null;
                _ai = null;
                _projectFiles = null;
                _sourceInventory = null;
                if (_projects.Count != 0)
                    await ActivateGameAsync(_projects[^1]);
            }
            if (_projects.All(item => item.Name.Length == 0) && _panelsDocked)
                TogglePanelDock();
            PublishProjectTabs();
            RememberProjects();
            UpdatePostControls();
        }

        private bool HasResourceWork(ProjectSessionView project)
            => _resources.Values.Any(request => ReferenceEquals(request.Owner, project));

        private bool HasProjectWork(ProjectSessionView project)
        {
            return _requestOwners.Any(item => ReferenceEquals(item.Value, project)
                && _imports.TryGetValue(item.Key, out var request) && request.IsBusy);
        }

        private void RefreshActivePanels()
        {
            foreach (var entry in _projects)
            {
                entry.Panels.SetActive(ReferenceEquals(entry, _activeProject) && entry.Layout.IsVisible && _windowClosing == false
                    && _applicationCover.IsBusy == false && _fullscreen?.IsActive != true && _agentFullscreen?.IsActive != true);
            }
        }

        private async Task HandleActivityActionAsync(ActivityActionRequestDto command)
        {
            ArgumentNullException.ThrowIfNull(command);
            var projectId = command.ProjectId;
            var id = command.ActivityId;
            var action = command.Action;
            var project = _activeProject;
            if (project == null || project.Id != projectId || project.Closing || _windowClosing || _selection.IsSwitching)
                throw new InvalidOperationException(
                    "The selected game changed. Choose its activity again.");

            if (action == ActivityActionEnum.CheckPages)
            {
                if (_checkingPages)
                    return;

                var pending = project.Activities.Snapshot()
                    .Where(activity => activity.IsResource == false && activity.Phase is "waiting" or "rejected")
                    .Select(activity => activity.DiffId).ToArray();

                var original = _ai;
                BrowserView? checkedPage = null;
                var errors = new List<string>();

                _checkingPages = true;

                try
                {
                    if (original != null && !HasAgentWork(original))
                        await CheckVisiblePageAsync(project, original);
                    foreach (var activityId in pending)
                    {
                        if (_activeProject != project || project.Closing || _windowClosing || _selection.IsSwitching)
                            break;

                        var current = project.Activities.Snapshot().SingleOrDefault(activity => activity.DiffId == activityId);
                        if (current == null || current.Phase is not ("waiting" or "rejected")
                            || project.Requests.TryGetValue(activityId, out var request) == false)
                            continue;

                        checkedPage = request.Agent;

                        try
                        {
                            await HandleActivityActionAsync(new ActivityActionRequestDto(projectId, activityId, ActivityActionEnum.ReadCode));
                        }
                        catch (Exception error)
                        {
                            errors.Add(current.Provider + ": " + error.Message);
                        }
                        if (_ai != checkedPage)
                            break;
                    }
                }
                finally
                {
                    _checkingPages = false;
                    if (_activeProject == project && original != null && _ai == checkedPage)
                        _providers?.RestoreBrowserSelection(original);
                }
                if (errors.Count > 0)
                    throw new InvalidOperationException(
                        string.Join(Environment.NewLine, errors));

                return;
            }

            if (action == ActivityActionEnum.CancelAll)
            {
                var running = project.Activities.Snapshot().Where(DiffActivityModel.CanCancel).Select(item => item.DiffId).ToArray();
                foreach (var activityId in running)
                {
                    var current = project.Activities.Snapshot().FirstOrDefault(item => item.DiffId == activityId);
                    if (current == null || DiffActivityModel.CanCancel(current) == false)
                        continue;

                    await HandleActivityActionAsync(new ActivityActionRequestDto(projectId, activityId, ActivityActionEnum.Cancel));
                }

                return;
            }

            var item = project.Activities.Snapshot().SingleOrDefault(activity => activity.DiffId == id)
                ?? throw new InvalidOperationException(
                    "This activity is no longer available.");

            if (item.IsResource && _resources.TryGetValue(id, out var resource))
            {
                await HandleResourceActionAsync(resource, action);
                return;
            }

            switch (action)
            {
                case ActivityActionEnum.ApplyUpdate:
                    if (item.IsResource || item.Phase is not ("ready" or "blocked") || _imports.TryGetValue(id, out var readyImport) == false || readyImport.RequestApply() == false)
                        throw new InvalidOperationException(
                            "This update is no longer ready to apply.");
                    break;
                case ActivityActionEnum.SelectAgent:
                    if (project.Requests.TryGetValue(id, out var request) == false
                        || _providers?.RestoreBrowserSelection(request.Agent) != true)
                        throw new InvalidOperationException(
                            "This activity's agent page is no longer open.");
                    break;
                case ActivityActionEnum.ReadCode:
                    if (item.IsResource || item.Phase is not ("waiting" or "rejected")
                        || _handoffBusy || _projectOperation || _applicationCover.IsBusy || _providers?.IsSettingsSaving == true
                        || project.Requests.TryGetValue(id, out var readRequest) == false
                        || _providers?.RestoreBrowserSelection(readRequest.Agent) != true)
                        throw new InvalidOperationException(
                            "This activity cannot read its agent page right now.");

                    _handoffBusy = true;
                    UpdatePostControls();

                    try
                    {
                        bool IsCurrent()
                            => _activeProject == project && _ai == readRequest.Agent && !project.Closing && !_windowClosing
                                && !_selection.IsSwitching && project.Requests.TryGetValue(id, out var live) && live == readRequest
                                && project.Activities.Snapshot().Any(entry => entry.DiffId == id && entry.Phase is "waiting" or "rejected");

                        var message = await readRequest.Agent.ReadCodeFromPageAsync(readRequest.Packet, CancellationToken.None, IsCurrent);
                        if (!_checkingPages && IsCurrent())
                            _providers.ShowPostingError(message);
                    }
                    finally
                    {
                        _handoffBusy = false;
                        UpdatePostControls();
                    }
                    break;
                case ActivityActionEnum.Cancel:
                    if (item.IsResource == false && item.Phase is "ready" or "blocked")
                    {
                        if (_imports.TryGetValue(id, out var pendingImport) == false || pendingImport.Pending is not { } pending)
                            throw new InvalidOperationException(
                                "This pending update is no longer available.");
                        if (await PendingUpdateDiscardView.ShowAsync(this, project.Name, pending) == false)
                            return;
                        if (project.Closing || _windowClosing || _imports.GetValueOrDefault(id) != pendingImport || pendingImport.BeginDiscard() == false)
                            throw new InvalidOperationException(
                                "The update changed while confirmation was open.");

                        _discarded.Add((pending.Binding, pending.Hash));
                        using (project.Activities.DeferNotifications())
                        {
                            pendingImport.Cancel();
                            project.Activities.Dismiss(id);
                            ForgetProjectRequest(project, id);
                        }
                        UpdatePostControls();
                        break;
                    }
                    if (item.Phase is not ("waiting" or "processing" or "rejected"))
                        throw new InvalidOperationException(
                            "This activity has finished or is already applying.");
                    using (project.Activities.DeferNotifications())
                    {
                        CancelProjectRequest(project, id);
                        if (project.Activities.Dismiss(id) == false)
                            throw new InvalidOperationException(
                                "This activity is already applying and cannot be removed yet.");
                        ForgetProjectRequest(project, id);
                    }
                    UpdatePostControls();
                    break;
                case ActivityActionEnum.Dismiss:
                    if (project.Activities.Dismiss(id) == false)
                        throw new InvalidOperationException(
                            "A running activity cannot be dismissed.");
                    ForgetProjectRequest(project, id);
                    UpdatePostControls();
                    break;
                case ActivityActionEnum.CopyError:
                    var copiedFailure = ResolveFailure();
                    if (Clipboard == null)
                        throw new InvalidOperationException(
                            "The clipboard is unavailable.");
                    var correction = await ActivityCorrectionComposer.ComposeAsync(item, copiedFailure);

                    await Clipboard.SetTextAsync(correction);
                    break;
                case ActivityActionEnum.OpenLog:
                    var loggedFailure = ResolveFailure();
                    if (loggedFailure.LogPath == null || _log == null)
                        throw new InvalidOperationException(
                            "This failure has no available diagnostic log.");
                    var path = _log.ResolveLogPath(loggedFailure.LogPath);
                    await OpenTextFileAsync(path);
                    break;
                case ActivityActionEnum.RemoveFailure:
                    project.Activities.RemoveFailure(id, ResolveFailure().Id);
                    break;
                case ActivityActionEnum.PostError:
                    await PostActivityErrorAsync(project, item, ResolveFailure());
                    break;
                default:
                    throw new InvalidOperationException(
                        "Unknown activity action.");
            }
            ActivityFailureDto ResolveFailure()
            {
                var failure = command.FailureId == null
                    ? item.Failures.FirstOrDefault()
                    : item.Failures.SingleOrDefault(entry => entry.Id == command.FailureId);

                return failure
                    ?? throw new InvalidOperationException(
                        "This activity error is no longer available.");
            }
        }

        private async Task PostActivityErrorAsync(ProjectSessionView project, DiffActivityDto activity, ActivityFailureDto failure)
        {
            if (_handoffBusy || _providers?.IsSettingsSaving == true || _projectOperation || _selection.IsSwitching || _windowClosing || _applicationCover.IsBusy)
                throw new InvalidOperationException(
                    "Another project operation is in progress. Try posting this error again when it finishes.");

            var providers = _providers
                ?? throw new InvalidOperationException(
                    "Agent browsers are unavailable.");

            if (project.Requests.TryGetValue(activity.DiffId, out var request) == false
                || providers.RestoreBrowserSelection(request.Agent) == false)
                throw new InvalidOperationException(
                    "This activity's agent page is no longer open.");

            var browser = request.Agent;

            using var postingTrace = new PostingAttemptTrace(_log
                  ?? Program.ErrorLog, "PostActivityErrorAsync");

            _handoffBusy = true;
            providers.ClearPostingError();
            UpdatePostControls();

            try
            {
                var correction = await ActivityCorrectionComposer.ComposeAsync(activity, failure);

                await Dispatcher.UIThread.InvokeAsync(() => browser.TryUpdateNativeControlPosition(), DispatcherPriority.Background);

                postingTrace.Mark("preparation-finished");
                var located = await LocatePostingTargetAsync(browser, postingTrace);
                if (located is not { } target)
                    return;

                if (ReferenceEquals(_activeProject, project) == false || ReferenceEquals(_ai, browser) == false
                    || project.Activities.Snapshot().Any(item => item.DiffId == activity.DiffId && item.Failures.Any(entry => entry.Id == failure.Id)) == false)
                {
                    throw new InvalidOperationException(
                        "The selected activity changed. Choose its error again.");
                }

                if (await browser.PostStudioPromptAsync(correction, target) == false)
                {
                    ReportPostingRefusal(new PostTargetResultDto(
                        "Click inside the agent's input area first, then try Post correction again.", "{\"reason\":\"prompt-not-inserted\"}"), postingTrace);

                    return;
                }

                project.ActivityPane.SetFailureExpanded(activity.DiffId, failure.Id, false);
                providers.ShowSendReminder(browser);
                ReportStatus("Error posted to " + activity.Provider + ". Review it before pressing Send.");
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                providers.ShowPostingError(error.Message);

                var diagnostic = error.Message;

                _ = _log?.RecordAsync("activity-error-post", diagnostic, activity.DiffId, activity.Provider, project.Name);

                throw;
            }
            finally
            {
                postingTrace.Mark("cleanup-start");
                _handoffBusy = false;
                UpdatePostControls();
                postingTrace.Mark("cleanup-finished");
            }
        }

        private void CancelProjectRequest(ProjectSessionView project, string id)
        {
            foreach (var item in _packets)
                if (item.Value.ActivityId == id && _requestOwners.TryGetValue(item.Key, out var owner)
                    && ReferenceEquals(owner, project) && _imports.TryGetValue(item.Key, out var request))
                    request.Cancel();
        }

        private async Task<bool> ConfirmAgentActivityCancellationAsync(IReadOnlyList<string> ids)
        {
            ArgumentNullException.ThrowIfNull(ids);
            var providers = _providers;
            if (providers == null || _windowClosing || _handoffBusy)
                return false;

            bool Affected(BrowserView browser)
                => providers.AgentFor(browser) is { } agent && ids.Contains(agent.Id, StringComparer.Ordinal);

            ProjectRequestModel[] PendingPatches()
                => _projects.SelectMany(project => project.Requests.Values)
                    .Where(request => Affected(request.Agent) && _imports.TryGetValue(request.Packet.ActivityId, out var session) && session.IsBusy).ToArray();

            ResourceRequestSession[] PendingResources()
                => _resources.Values.Where(resource => resource.IsListening && Affected(resource.Agent)).ToArray();

            var patches = PendingPatches();
            var resources = PendingResources();
            if (patches.Length == 0 && resources.Length == 0)
                return true;

            var names = patches.Select(request => request.Provider).Concat(resources.Select(resource => resource.Provider)).Distinct().ToArray();
            var dialog = new AgentActivitiesDialog(string.Join(", ", names), patches.Length, resources.Length);
            if (await dialog.ShowOwnedAsync(providers.SettingsOverlay
                ?? this) == false || _windowClosing || ReferenceEquals(providers, _providers) == false || _handoffBusy)
                return false;

            // Re-snapshot after confirmation: an activity may have completed while the user decided.
            patches = PendingPatches();
            resources = PendingResources();
            foreach (var request in patches)
                if (_imports.TryGetValue(request.Packet.ActivityId, out var session))
                    session.Cancel();

            try
            {
                await Task.WhenAll(patches.Select(request => request.Completion)
                    .Concat(resources.Select(resource => resource.DisposeAsync().AsTask())));

                foreach (var request in patches)
                {
                    var id = request.Packet.ActivityId;
                    if (_requestOwners.TryGetValue(id, out var owner))
                    {
                        owner.Activities.Dismiss(id);
                        ForgetProjectRequest(owner, id);
                    }
                }
                foreach (var resource in resources)
                {
                    _resources.Remove(resource.Id);
                    resource.Owner.Activities.SetResourceState(resource.Id, "canceled", "Canceled for agent settings");
                    resource.Owner.Activities.Dismiss(resource.Id);
                }

                return _windowClosing == false && ReferenceEquals(providers, _providers);
            }
            finally
            {
                UpdatePostControls();
            }
        }

        private int RestorePosition(string name)
            => Array.FindIndex(_restoreOrder, item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase));

        private void PublishProjectTabs()
        {
            RefreshActivePanels();
            _newGameSources?.SetOpenGames(_projects.Select(project => project.Name));

            var tabs = _projects.Where(project => (project.Name.Length != 0 || HasResourceWork(project)) && project.Closing == false)
                .Select(project => new ProjectTabDto(project.Id, project.Name.Length == 0
                    ? "Workspace"
                    : project.Name, project.Unread, HasProjectWork(project) || HasResourceWork(project), project.UnreadFaultId != null,
                    project.Browser.PreviewRecovery, project.Browser.PreviewStatus, project.Files.State.HasProject)).ToArray();

            if (_pendingGames.Count > 0)
            {
                // A session may already be registered for cleanup while its browser is still being bound.
                tabs = tabs.Where(tab => _pendingGames.Contains(tab.Name) == false)
                    .Concat(_pendingGames.Select(name => ProjectTabDto.Pending(name)))
                    .OrderBy(tab => RestorePosition(tab.Name)).ToArray();
            }

            _gameTabs.Present(_activeProject?.Id
                  ?? "", tabs);
        }

        private void ReorderGameTabs(string id, string? beforeId)
        {
            if (_windowClosing || _nativeGameDialogOpen || _restoringProjects || _projectOperation || _handoffBusy || _selection.IsSwitching)
                return;

            var project = _projects.FirstOrDefault(item => item.Id == id && item.Closing == false);

            var before = beforeId == null
                ? null
                : _projects.FirstOrDefault(item => item.Id == beforeId && item.Closing == false);

            if (project == null || beforeId == id || beforeId != null && before == null)
                return;

            var original = _projects.IndexOf(project);
            _projects.Remove(project);

            var destination = before == null
                ? _projects.Count
                : _projects.IndexOf(before);

            _projects.Insert(destination, project);
            if (original == destination)
                return;

            PublishProjectTabs();
            RememberProjects();
        }

        private async Task StartActivityAsync()
        {
            var owner = _activeProject;
            var ai = _ai;
            var providers = _providers;
            if (owner == null || ai == null || providers == null || owner.Closing || owner.StorageBusy
                || owner.HistoryBusy || owner.Files.State.CanExport == false || _windowClosing || WaitingForGame
                || _handoffBusy || providers.IsSettingsSaving || _projectOperation || _selection.IsSwitching || _applicationCover.IsBusy
                || _resources.Values.Any(request => ReferenceEquals(request.Agent, ai) && request.IsListening)
                || owner.Requests.Any(item => ReferenceEquals(item.Value.Agent, ai)
                    && _imports.TryGetValue(item.Key, out var active) && active.IsBusy))
                return;

            var agentId = providers.SelectedAgentId;
            var provider = providers.SelectedProvider;

            var outgoingFormat = AgentDiffFormats.Resolve(providers.AgentFor(ai)?.DiffFormat
                  ?? AgentDiffFormatEnum.Default);

            _handoffBusy = true;
            UpdatePostControls();
            ProjectPacketDto? packet = null;
            ProjectActivityLease? activityAdmission = null;

            try
            {
                activityAdmission = owner.Files.Engine?.AdmitActivity();
                var listenerId = await Task.Run(() => owner.Files.ListenerId(agentId));

                if (owner.ListenerCleanup.TryGetValue(listenerId, out var cleanup))
                {
                    await cleanup;
                    owner.ListenerCleanup.Remove(listenerId);
                }

                if (ReferenceEquals(owner, _activeProject) == false || ReferenceEquals(ai, _ai) == false
                    || owner.Closing || _windowClosing)
                    throw new InvalidOperationException(
                        "The selected game or agent changed. Try Start activity again.");

                packet = new ProjectPacketDto(Array.Empty<string>(), "", "", listenerId, owner.Name)
                {
                    ActivityId = "task-" + Guid.NewGuid().ToString("N"), OutgoingFormat = outgoingFormat
                };

                await ai.BeginDiffWatchAsync(packet);

                if (ReferenceEquals(owner, _activeProject) == false || ReferenceEquals(ai, _ai) == false
                    || owner.Closing || _windowClosing)
                    throw new InvalidOperationException(
                        "The selected game or agent changed while starting the activity.");

                if (activityAdmission != null)
                {
                    owner.Files.Engine!.AdoptActivity(packet.ActivityId, activityAdmission);
                    activityAdmission = null;
                }

                owner.Activities.BeginForAgent(packet.ActivityId, provider, owner.Name, "Manually started activity", providers.AgentFor(ai));
                StartImport(owner, new ProjectRequestModel(ai, packet, provider));
                _log?.TryWrite("activity-start", "Manual start completed a fresh page snapshot; no upload or prompt post.", listenerId, provider, owner.Name);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                if (packet != null)
                    await ai.StopDiffWatchAsync(packet.DiffId);
                ReportStatus("Could not start activity: " + error.Message, true);
                _log?.TryWrite("activity-start", error.Message, packet?.DiffId, provider, owner.Name);
            }
            finally
            {
                activityAdmission?.Dispose();
                _handoffBusy = false;
                UpdatePostControls();
            }
        }

        private void StartImport(ProjectSessionView owner, ProjectRequestModel request, string? validatedBody = null, UpdatePreviewDto? preview = null)
        {
            var ai = request.Agent;
            var packet = request.Packet;

            var log = _log
                ?? throw new InvalidOperationException(
                    "The workspace logger is unavailable.");

            if (_imports.Remove(packet.ActivityId, out var previous))
                previous.Dispose();
            var agent = _providers?.AgentFor(ai);

            var session = new DiffImportSession(ai, owner.Browser, owner.Files, log, request.Provider, owner.ApplicationGate)
            {
                Preview = preview,
                AlreadyOffered = hash => AlreadyOffered(owner, packet.DiffId, hash),
                TaskDescription = owner.Activities.Snapshot().FirstOrDefault(item => item.DiffId == packet.ActivityId)?.Task
                    ?? packet.LaunchMessage,
                Agent = new HistoryAgentDto(request.Provider, agent?.Id, agent?.Url, agent?.IconSource)
            };

            _imports[packet.ActivityId] = session;
            _packets[packet.ActivityId] = packet;
            owner.Activities.SetFeedbackContext(packet.ActivityId,
                new ActivityFeedbackContextDto(StudioRuntime.Folders.Root, packet.DiffId, packet.OutgoingFormat, packet.MaxProjectPartBytes, packet.ProjectPartCount, packet.Upload));
            _requestOwners[packet.ActivityId] = owner;
            owner.Requests[packet.ActivityId] = request;

            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            request.Completion = completion.Task;
            owner.ImportTasks.Add(request.Completion);
            _importTasks.Add(request.Completion);

            ObserveImport(owner, session, packet.ActivityId);

            _ = RunAsync();

            async Task RunAsync()
            {
                try
                {
                    if (validatedBody == null)
                        await session.RunAsync(packet);
                    else
                        await session.RunValidatedAsync(packet, validatedBody);
                    completion.TrySetResult(true);
                }
                catch (Exception error)
                {
                    _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                    completion.TrySetException(error);
                }
            }
        }

        private void ObserveImport(ProjectSessionView owner, DiffImportSession session, string id)
        {
            session.ChangedEvt += (phase, message) =>
            {
                if (_imports.TryGetValue(id, out var current) && ReferenceEquals(session, current))
                {
                    if (phase is DiffImportPhaseEnum.Ready or DiffImportPhaseEnum.Blocked)
                        owner.Activities.SetPendingBody(id, session.Pending?.Body, session.CanApply, session.Preview);
                    if (phase == DiffImportPhaseEnum.Ready)
                        _taskbarAttention.Notify();
                    owner.Activities.SetState(id, phase, message);
                    if (phase == DiffImportPhaseEnum.Succeeded)
                    {
                        owner.Activities.Dismiss(id);
                        ForgetProjectRequest(owner, id);
                    }
                    if (owner.Activities.IsDeferringNotifications == false)
                        UpdatePostControls();
                }
            };

        }

        private bool AlreadyOffered(ProjectSessionView project, string binding, string hash)
            => _discarded.Contains((binding, hash)) || _imports.Any(pair =>
                _requestOwners.GetValueOrDefault(pair.Key) == project && pair.Value.Pending?.Hash == hash);

        private bool HasAgentWork(BrowserView page)
            => _projects.Any(owner => owner.Requests.Any(pair => pair.Value.Agent == page && _imports.GetValueOrDefault(pair.Key)?.IsBusy == true))
                || _resources.Values.Any(resource => resource.Agent == page && resource.IsListening);

        private async Task CheckVisiblePageAsync(ProjectSessionView project, BrowserView page)
        {
            if (_handoffBusy || _projectOperation || _applicationCover.IsBusy || _providers?.IsSettingsSaving == true
                || _providers?.AgentFor(page) is not { } agent || project.Files.Engine is not { } engine)
                return;

            bool Current()
                => _activeProject == project && _ai == page && page.IsVisible && !project.Closing && !_windowClosing
                    && !_selection.IsSwitching && !HasAgentWork(page) && _providers?.AgentFor(page)?.Id == agent.Id;

            if (!Current())
                return;
            _handoffBusy = true;
            UpdatePostControls();

            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var metadata = await engine.Metadata.ReadAsync(timeout.Token);
                if (!Current() || !metadata.Bindings.TryGetValue(agent.Id, out var binding))
                    return;

                if (project.ListenerCleanup.TryGetValue(binding, out var cleanup))
                {
                    await cleanup.WaitAsync(timeout.Token);
                    project.ListenerCleanup.Remove(binding);
                    if (!Current())
                        return;
                }

                var packet = new ProjectPacketDto(Array.Empty<string>(), "", "", binding, project.Name)
                {
                    ActivityId = "task-" + Guid.NewGuid().ToString("N"),
                    OutgoingFormat = null
                };

                var candidates = await page.DiscoverPatchesAsync(packet, Current, timeout.Token);
                await OfferDiscoveryAsync(project, page, agent, packet, candidates, Current, timeout.Token);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("page-discovery", error, context: "Check pages");
            }
            finally
            {
                _handoffBusy = false;
                UpdatePostControls();
            }
        }

        private async Task OfferDiscoveryAsync(ProjectSessionView project, BrowserView page, AgentDefinitionDto agent,
            ProjectPacketDto packet, IReadOnlyList<string> candidates, Func<bool> current, CancellationToken token)
        {
            var engine = project.Files.Engine!;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidate in candidates)
            {
                if (!current() || token.IsCancellationRequested)
                    return;
                var body = PatchResponse.Normalize(candidate);
                var hash = DiffImportSession.Hash(body);
                if (!seen.Add(hash) || AlreadyOffered(project, packet.DiffId, hash)
                    || engine.CurrentHistory.Entries.Any(entry => entry.DiffId == "diff-" + hash)
                    || await Task.Run(() => project.Files.WasPatchApplied(hash), token))
                    continue;

                var assessment = await project.Browser.ValidateDiffAsync("diff-" + hash, body, token);
                if (!assessment.Valid || AlreadyOffered(project, packet.DiffId, hash))
                    continue;
                if (!current() || token.IsCancellationRequested)
                    return;

                const string prefix = "GAMESTUDIO_DIFF_SUMMARY:";
                var summary = body.Split('\n').LastOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..].Trim();
                engine.AdoptActivity(packet.ActivityId, engine.AdmitActivity());
                project.Activities.BeginForAgent(packet.ActivityId, agent.Name, project.Name,
                    string.IsNullOrWhiteSpace(summary)
                        ? "Game update from " + agent.Name
                        : summary, agent);
                StartImport(project, new ProjectRequestModel(page, packet, agent.Name), body, assessment.Preview);
                return;
            }
        }

        private void ForgetProjectRequest(ProjectSessionView owner, string id)
        {
            if (owner.Requests.Remove(id, out var request))
                owner.ListenerCleanup[request.Packet.DiffId] = request.Completion;
            if (_imports.Remove(id, out var session))
                session.Dispose();
            _packets.Remove(id);
            _requestOwners.Remove(id);
        }

        private void ResetSourceContext()
        {
            _sourceOpenVersion++;
            _sourceContext.Reset();
            _snapshotMenuVersion++;
            _postingBar.SnapshotPicker.Reset();
            _resourceMenuVersion++;
            _postingBar.ResourcePicker.Reset();
            _ = PrepareSourceInventoryAsync();
            _providers?.ClearPostingError();
        }

        private void RememberProjects()
        {
            if (WaitingForGame || _windowClosing || _workspaceRoot is not string folder)
                return;

            // A switch during startup must never truncate the next session to only the ready tabs.
            var names = _restoringProjects
                ? _restoreOrder
                : _projects.Where(project => project.Closing == false && project.Name.Length != 0).Select(project => project.Name).ToArray();

            var active = _activeProject?.Name;
            if (string.IsNullOrEmpty(active))
                active = null;
            _settingsWriteTask = RememberProjectsAsync(_settingsWriteTask, folder, names, active);
        }

        private async Task RememberProjectsAsync(Task previous, string folder, string[] names, string? active)
        {
            await previous;

            try
            {
                await Task.Run(() => _settings.SaveOpenGames(folder, names, active));
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                _log?.TryWrite("settings", "Could not remember project tabs: " + error.Message);
            }
        }

        private void ReportStatus(string message, bool error = false)
        {
            Debug.WriteLine("Game Studio: " + message);

            if (error && _windowClosing == false)
                _notice.Show(message);
        }

        private void ShowBrowserError(string message)
        {
            _log?.TryWrite("browser", message);
            ReportStatus("Browser: " + message, true);
        }

        private void SetAgentFullscreen(bool fullscreen)
        {
            if (_providers is not { } providers || (_agentFullscreen?.IsActive == true) == fullscreen)
                return;
            if (fullscreen && providers.ActiveBrowser == null)
                return;

            if (fullscreen)
            {
                SetGameFullscreen(false);
                _beforeAgentFullscreen = base.WindowState;

                var chrome = providers.FullscreenChrome.Concat(_projects.Select(project => (Control)project.Layout))
                    .Concat(new Control[] { _toolbarFrame, _gameArea, _sidePanels, _panelDivider }).ToList();

                if (_browserDivider != null)
                    chrome.Add(_browserDivider);
                _agentFullscreen = new GameFullscreenView(providers, providers.FullscreenBrowser, chrome);
            }

            var presentation = _agentFullscreen
                ?? throw new InvalidOperationException(
                    "Agent fullscreen is unavailable.");

            presentation.SetFullscreen(fullscreen);
            providers.SetBrowserPresentation(fullscreen);
            UpdatePostControls();
            RefreshActivePanels();

            base.WindowState = fullscreen
                ? WindowState.FullScreen
                : _beforeAgentFullscreen;
        }

        private void SetApplicationFullscreen(bool fullscreen)
        {
            if (_applicationFullscreen == fullscreen)
                return;

            SetGameFullscreen(false);
            SetAgentFullscreen(false);
            if (fullscreen)
                _beforeApplicationFullscreen = base.WindowState;
            _applicationFullscreen = fullscreen;

            base.WindowState = fullscreen
                ? WindowState.FullScreen
                : _beforeApplicationFullscreen;

            foreach (var project in _projects)
                project.Browser.SetApplicationFullscreen(fullscreen);
            _providers?.SetApplicationFullscreen(fullscreen);

            var title = fullscreen
                ? "Exit app fullscreen (Esc)"
                : "Fullscreen app (Esc to exit)";

            ToolTip.SetTip(_applicationFullscreenButton, title);
            Avalonia.Automation.AutomationProperties.SetName(_applicationFullscreenButton, title);
            HideApplicationFullscreenHint();
            if (fullscreen)
            {
                _applicationFullscreenHint.PlacementTarget = _applicationFullscreenButton;
                _applicationFullscreenHint.IsOpen = true;
                _applicationFullscreenHintTimer.Start();
            }
        }

        private void HideApplicationFullscreenHint()
        {
            _applicationFullscreenHintTimer.Stop();
            _applicationFullscreenHint.IsOpen = false;
            _applicationFullscreenHint.PlacementTarget = null;
        }

        private void SetGameFullscreen(bool fullscreen)
        {
            if (fullscreen)
                SetAgentFullscreen(false);
            if (_fullscreen == null || _fullscreen.IsActive == fullscreen)
                return;

            if (fullscreen)
                _beforeGameFullscreen = base.WindowState;

            _fullscreen.SetFullscreen(fullscreen);
            _activeProject?.SetGameFrameFullscreen(fullscreen);
            _providers?.SetOccluded(fullscreen);
            RefreshActivePanels();

            base.WindowState = fullscreen
                ? WindowState.FullScreen
                : _beforeGameFullscreen;

            _ = SetPresentationAsync(fullscreen);
            UpdatePostControls();
        }

        private async Task SetPresentationAsync(bool fullscreen)
        {
            try
            {
                if (_studio != null)
                    await _studio.SetPresentationAsync(fullscreen);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                ShowBrowserError(error.Message);
            }
        }

        private async void OnWindowActivated(object? sender, EventArgs args)
        {
            if (_activeProject is not { Closing: false } project)
                return;

            try
            {
                // Let the window finish restoring its previous keyboard target first.
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (base.IsActive && _windowClosing == false && _nativeGameDialogOpen == false
                        && _applicationCover.IsBusy == false && _agentFullscreen?.IsActive != true
                        && ReferenceEquals(project, _activeProject) && project.Closing == false)
                    {
                        await project.Browser.FocusGameAsync();
                    }
                }, DispatcherPriority.Input);
            }
            catch (Exception error)
            {
                _log?.TryWriteError("activation-focus", error, projectName: project.Name);
            }
        }

        private async void OnClosing(object? sender, WindowClosingEventArgs args)
        {
            if (_closeReady)
                return;

            args.Cancel = true;

            if (_windowClosing)
                return;
            if (_closeConfirmationPending)
            {
                ApplicationCloseDialog.BringToFront(this);

                return;
            }

            if (_handoffBusy)
            {
                ReportStatus("Please wait for the prompt transfer to finish before closing.");

                return;
            }

            _closeConfirmationPending = true;

            try
            {
                var activeCount = _projects.Sum(project => project.Activities.ActiveCount);
                if (activeCount > 0 && await ApplicationCloseDialog.ShowAsync(this, activeCount) == false)
                    return;

                await SaveOpenDraftsAsync();
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                _log?.TryWrite("shutdown", "Close confirmation failed: " + error.Message);
                ReportStatus("Game Studio stayed open. " + error.Message, true);

                return;
            }
            finally
            {
                _closeConfirmationPending = false;
            }

            _windowClosing = true;
            _clipboard.Dispose();
            _startupLifetime.Cancel();
            _notice.Clear();
            base.IsEnabled = false;
            ReportStatus("Closing browsers and project…");

            try
            {
                try
                {
                    await _startupTask;

                    await _workspaceLoadTask;
                }
                catch (OperationCanceledException) when (_startupLifetime.IsCancellationRequested)
                {
                    // The startup owner has released its session before shutdown continues.
                }
                catch (Exception error)
                {
                    _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                    _log?.TryWrite("startup", "Startup ended while closing: " + error.Message);
                }
                await _deleteCompletion;

                await _copyGameCompletion;

                await CloseProjectAsync();

                await GamePreviewProcess.DrainTemporaryAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                _log?.TryWrite("shutdown", error.ToString());
            }
            finally
            {
                _closeReady = true;
                _startupLifetime.Dispose();
                base.Close();
            }
        }

        private async Task ChangeThemeAsync(string name)
        {
            _theme.IsEnabled = false;

            try
            {
                await Task.Run(() => _settings.SaveTheme(name));
                StudioTheme.Select(name);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                _theme.SelectedItem = StudioTheme.Name;
                ReportStatus("Could not save the Studio theme: " + error.Message, true);
            }
            finally
            {
                _theme.IsEnabled = _windowClosing == false;
            }
        }

        private Task CloseProjectAsync()
        {
            return _projectCloseTask ??= CloseProjectCoreAsync();
        }

        private async Task CloseProjectCoreAsync()
        {
            _recovery?.StopScan();
            await _scanTask;

            _landingLifetime?.Cancel();

            await _landingTask;
            _landingRoot = null;
            _landing.Clear();
            _demoCopies.Clear();
            _clipboard.SetRequests(Array.Empty<DiffClipboardRequestDto>());
            var clock = Stopwatch.StartNew();
            var timings = new StringBuilder("Elapsed from cleanup start:\n");

            foreach (var project in _projects)
            {
                project.Closing = true;
                project.ResourcePane.Dispose();
            }

            await Task.WhenAll(_projects.Select(project => project.ResourcePane.Completion));

            await Task.WhenAll(_projects.Select(DrainResourceCapturesAsync));

            foreach (var resource in _resources.Values.ToArray())
                await resource.DisposeAsync();
            _resources.Clear();

            await _selection.WhenIdle;

            await Task.WhenAll(_projects.Select(project => project.SettingsCompletion));

            await _publishCompletion;

            await _copyGameCompletion;

            await Task.WhenAll(_projects.Select(project => project.StorageCompletion));

            await Task.WhenAll(_projects.Select(project => project.HistoryCompletion));

            timings.AppendLine("Storage and history transactions drained: " + clock.ElapsedMilliseconds + " ms");
            var log = _log;
            var files = _projectFiles;
            var transfer = _transfer;
            var importTask = Task.WhenAll(_importTasks);
            _importTasks.Clear();
            await _settingsWriteTask;

            await _themeWriteTask;
            foreach (var project in _projects)
            {
                project.History.Reset();
                await project.History.Completion;

                await project.History.Draft.Cleanup;
            }

            if (_providers != null)
                await _providers.WaitForSettingsAsync();

            _sourceInventory?.Dispose();
            _sourceInventory = null;
            _projectFiles = null;
            _transfer = null;
            _studioContent = null;

            try
            {
                SetGameFullscreen(false);
                SetAgentFullscreen(false);
                _fullscreen = null;
                _agentFullscreen = null;
                foreach (var session in _imports.Values)
                    session.Dispose();

                _imports.Clear();
                _packets.Clear();
                _requestOwners.Clear();
                _sourceOpenVersion++;
                _sourceContext.Reset();
                _snapshotMenuVersion++;
                _postingBar.SnapshotPicker.Reset();
                _resourceMenuVersion++;
                _postingBar.ResourcePicker.Reset();
                _providers?.ClearPostingError();
                _promptHistory.Reset();
                _providers?.CloseBrowsers();
                timings.AppendLine($"AI controllers closed: {clock.ElapsedMilliseconds} ms");
                _providers = null;
                _ai = null;

                // Let an already committed import finish journaling before closing its shell.
                await importTask;

                foreach (var project in _projects)
                {
                    await project.ApplicationGate.WaitAsync();
                    project.ApplicationGate.Release();
                    project.Browser.CloseBrowser();
                    project.ActivityPane.Dispose();
                    project.ResourcePane.Dispose();

                    await project.ResourcePane.Completion;

                    await Task.Run(() =>
                    {
                        project.Inventory.Dispose();
                        project.Files.Dispose();
                    });

                    await project.Files.EngineCompletion;
                }
                _projects.Clear();
                _activeProject = null;
                _studio = null;
                timings.AppendLine($"Studio controller closed: {clock.ElapsedMilliseconds} ms");

                foreach (var control in new Control[]
                {
                    _prompt,
                    _postingBar,
                    _promptHistory
                })
                {
                    if (control.Parent is Panel parent)
                        parent.Children.Remove(control);
                }

                _sidePanels.Children.Clear();
                _gamePages.Children.Clear();
                _browsers.Children.Clear();
            }
            finally
            {
                if (_log is { } errorLog)
                    await errorLog.ErrorCompletion;

                if (_logRetention is { } retention)
                {
                    _logRetention = null;

                    await retention.StopAsync();
                }

                await ReleaseProjectResourcesAsync(importTask, files, transfer, log, clock, timings);
            }
        }

        private static async Task ReleaseProjectResourcesAsync(
            Task importTask,
            ProjectFilesProxy? files,
            ProjectTransfer? transfer,
            AppLog? log,
            Stopwatch clock,
            StringBuilder timings)
        {
            try
            {
                try
                {
                    await importTask;
                    timings.AppendLine($"Import worker finished: {clock.ElapsedMilliseconds} ms");
                }
                finally
                {
                    await Task.Run(() =>
                    {
                        try
                        {
                            files?.Dispose();
                        }
                        finally
                        {
                            transfer?.Dispose();
                        }
                    });
                }

                timings.AppendLine($"File watcher and handoff files released: {clock.ElapsedMilliseconds} ms");
            }
            finally
            {
                if (log != null)
                {
                    var report = timings.ToString();
                    await Task.Run(() => log.TryWrite("shutdown", report));
                }
            }
        }

        private async Task PrepareSourceInventoryAsync()
        {
            var cache = _sourceInventory;
            var files = _projectFiles;
            var path = GetSourceContextPath();
            var version = _sourceOpenVersion;
            if (cache == null || path == null)
                return;

            try
            {
                await ValidateSourcePathAsync(files, path);
                if (version == _sourceOpenVersion && ReferenceEquals(cache, _sourceInventory) && _windowClosing == false)
                    cache.Prepare(path);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("source-preparation", error);

                // The explicit Source action reports errors; optional preparation never interrupts startup.
            }
        }

        private static Task ValidateSourcePathAsync(ProjectFilesProxy? files, string path)
        {
            var isLive = files != null && files.State.GamePath == path;

            return Task.Run(() =>
            {
                if (isLive && files?.ActiveGamePath != path)
                    throw new IOException(
                        "The project changed before its source could be read.");
            });
        }

        private string? GetSourceContextPath()
        {
            return _projectFiles?.State.HasProject == true
                ? _projectFiles.State.GamePath
                : null;
        }

        private async Task OpenTextFileAsync(string path)
        {
            if (path.Length < 260)
            {
                await Task.Run(() => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }));

                return;
            }

            var text = await File.ReadAllTextAsync(path);
            if (_windowClosing == false)
                await ReadOnlyDetailsView.ShowAsync(this, Path.GetFileName(path), string.Empty,
                    new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, "LongPathText");
        }

        private async Task ViewSourceAsync(string uid)
        {
            var files = _projectFiles;
            var version = _sourceOpenVersion;
            if (files == null || _windowClosing || _selection.IsSwitching)
                return;

            try
            {
                var path = await Task.Run(() => SourcePreviewFile.Create(files.CaptureSource().CopyHtml(), uid, StudioRuntime.Folders.Temp));
                if (_windowClosing || version != _sourceOpenVersion || ReferenceEquals(files, _projectFiles) == false)
                    return;

                await OpenTextFileAsync(path);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                if (_windowClosing == false && version == _sourceOpenVersion)
                    ReportStatus("Could not view source: " + error.Message, true);
            }
        }

        private async Task OpenSourceContextAsync()
        {
            var cache = _sourceInventory;
            var files = _projectFiles;
            var path = GetSourceContextPath();
            var version = ++_sourceOpenVersion;

            if (cache == null || path == null || _handoffBusy || _selection.IsSwitching || _windowClosing)
                return;

            _sourceContext.SetLoading(true);

            try
            {
                await ValidateSourcePathAsync(files, path);

                var resources = await cache.GetResourcesAsync(path);

                if (version == _sourceOpenVersion && ReferenceEquals(cache, _sourceInventory)
                    && _windowClosing == false && _handoffBusy == false && path == GetSourceContextPath())
                    _sourceContext.ShowResources(resources);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                if (version == _sourceOpenVersion && ReferenceEquals(cache, _sourceInventory) && _windowClosing == false)
                {
                    _log?.TryWrite("source-context", error.ToString());
                    _providers?.ShowPostingError("Could not read source context: " + error.Message);
                }
            }
            finally
            {
                if (version == _sourceOpenVersion)
                    _sourceContext.SetLoading(false);
            }
        }

        private ProjectFilesProxy? _agentPreviewFiles;
        private long _agentPreviewVersion = -1;
        private long _agentPreviewGeneration;

        private async void RefreshAgentUploadPreview()
        {
            var providers = _providers;
            var files = _activeProject?.Files;
            if (providers?.IsAgentSettingsOpen != true || _windowClosing)
            {
                _agentPreviewFiles = null;
                _agentPreviewGeneration++;

                return;
            }
            if (ReferenceEquals(files, _agentPreviewFiles) && (files?.ChangeVersion
                    ?? -1) == _agentPreviewVersion)
                return;

            _agentPreviewFiles = files;

            _agentPreviewVersion = files?.ChangeVersion
                ?? -1;

            var generation = ++_agentPreviewGeneration;
            var name = _activeProject?.Name;
            providers.SetUploadPreview(null, name);
            if (files == null)
                return;

            try
            {
                var version = _agentPreviewVersion;
                var source = await Task.Run(files.CaptureExportSnapshot);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (generation != _agentPreviewGeneration || ReferenceEquals(files, _activeProject?.Files) == false || providers.IsAgentSettingsOpen == false)
                        return;
                    if (files.ChangeVersion != version)
                    {
                        _agentPreviewFiles = null;
                        RefreshAgentUploadPreview();

                        return;
                    }

                    providers.SetUploadPreview(source, name);
                });
            }
            catch (Exception error)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (generation == _agentPreviewGeneration)
                        providers.SetUploadPreviewError(name, error.Message);
                });
            }
        }

        private bool SelectedAgentHasProjectWork()
            => _ai != null && _activeProject != null && _activeProject.Requests.Any(item =>
                ReferenceEquals(item.Value.Agent, _ai) && _imports.TryGetValue(item.Key, out var active) && active.IsBusy);

        private bool SelectedAgentHasResourceWork()
            => _ai != null && _resources.Values.Any(request => ReferenceEquals(request.Agent, _ai) && request.IsListening);

        private void UpdatePostControls()
        {
            _activeProject?.ActivityPane.SetPageAvailable(_ai?.IsVisible == true);
            RefreshAgentUploadPreview();
            UpdateLanding();

            var gameControlsAvailable = _landing.IsVisible == false && _studioContent != null && _nativeGameDialogOpen == false
                && WaitingForGame == false && _projectOperation == false && _windowClosing == false && _selection.IsSwitching == false;

            _gameTabs.SetTabAvailability(gameControlsAvailable && _handoffBusy == false, gameControlsAvailable, _restoringProjects);
            if (_activeProject != null)
                _prompt = _activeProject.Workspace.ActiveInput;
            UpdateClipboardRequests();
            foreach (var project in _projects)
            {
                project.Workspace.SetPostingBusy(_handoffBusy);
                var changesAtRisk = HasProjectWork(project);
                var locked = project.UpdateFileBusy(_handoffBusy, changesAtRisk);
                _ = SetProjectBusyAsync(project.Browser, locked, changesAtRisk);
            }

            RefreshWorkspaceButton();

            _providers?.SetHandoffBusy(_handoffBusy || _selection.IsSwitching);
            _providers?.SetWorkspaceReady(HasGameUi);
            _workspaceSurface.IsVisible = HasGameUi;
            _cycleLayout.IsEnabled = _providers?.PromptVisible == true;
            foreach (var project in _projects)
                UpdatePanelPresentation(project);
            var panelsVisible = HasGameUi && _fullscreen?.IsActive != true && _agentFullscreen?.IsActive != true;
            _gameArea.IsVisible = HasGameUi && _agentFullscreen?.IsActive != true;
            if (_browserDivider != null)
                _browserDivider.IsVisible = panelsVisible;
            _gameTabs.IsVisible = panelsVisible;
            _sidePanels.IsVisible = panelsVisible && _panelsDocked;
            _panelDivider.IsVisible = panelsVisible && _panelsDocked && DevelopmentSwitches.OverlayRightPanels == false;
            _providers?.SetConfigurationBusy(_handoffBusy || _imports.Values.Any(session => session.IsBusy) || _resources.Count != 0);
            _providers?.SetAwaiting(_imports.Where(item => item.Value.IsListening && _requestOwners[item.Key].Requests.ContainsKey(item.Key)).Select(item => _requestOwners[item.Key].Requests[item.Key].Agent).Concat(_resources.Values.Where(request => request.IsListening).Select(request => request.Agent)).Distinct().ToArray());

            var projectBusy = SelectedAgentHasProjectWork();
            var activeBusy = projectBusy || SelectedAgentHasResourceWork();

            // Routine game storage traffic must not pulse the action. Wait for it only when posting.
            var enabled = _selection.IsSwitching == false && WaitingForGame == false
                && (string.IsNullOrWhiteSpace(_prompt.Text) == false || _activeProject?.Workspace is { IsCreating: true, HasStartingPoint: true }) && _handoffBusy == false
                && _activeProject?.Closing != true && activeBusy == false
                && _projectFiles?.State.CanExport == true && _windowClosing == false;

            var available = _selection.IsSwitching == false && WaitingForGame == false && _ai != null && _handoffBusy == false
                && _activeProject?.Closing != true && _windowClosing == false && _projectFiles?.State.CanExport == true;

            var mode = _activeProject?.Workspace.SelectedMode
                  ?? PromptRequestModeEnum.Project;

            _postingBar.SetActivityAvailability(available && activeBusy == false && _projectOperation == false
                && _activeProject?.StorageBusy != true && _activeProject?.HistoryBusy != true && _applicationCover.IsBusy == false);
            _postingBar.AttachWorkspace(_activeProject?.Workspace);
            _postingBar.SetRequestMode(mode);
            _postingBar.SetCreation(_activeProject?.Workspace.IsCreating == true);
            _postingBar.SetResourcePreference(_providers?.SelectedAgentPrefersResources == true);
            _postingBar.SetAvailability(available, enabled);

            _postingBar.SnapshotPicker.SetCaptureAvailable(_activeProject?.Browser.CanCaptureGameScreenshot == true);

            var canAttach = _postingBar.AttachToAgent == false || _ai != null && activeBusy == false && _providers?.IsSettingsSaving != true;

            _postingBar.SnapshotPicker.IsEnabled = canAttach && _activeProject != null && _activeProject.Closing == false
                && _projectFiles?.State.CanExport == true && _selection.IsSwitching == false && WaitingForGame == false
                && _handoffBusy == false && _projectOperation == false && _windowClosing == false && _applicationCover.IsBusy == false;

            _postingBar.SetPromptAvailability(activeBusy == false && _selection.IsSwitching == false && _activeProject != null
                && _ai != null && WaitingForGame == false && _handoffBusy == false && _projectOperation == false
                && _applicationCover.IsBusy == false && _windowClosing == false && _activeProject.Closing == false
                && _activeProject.Workspace.HasDrafts && _activeProject.History.Draft.Change == false);

            var resourceAvailable = _activeProject != null && _windowClosing == false
                && _selection.IsSwitching == false && WaitingForGame == false && _handoffBusy == false
                && _projectOperation == false && _activeProject.Closing == false && _applicationCover.IsBusy == false;

            _postingBar.DirectAttachments.IsEnabled = resourceAvailable;
            _postingBar.SetLibraryAvailability(resourceAvailable && canAttach);
            _postingBar.SetAgentBusy(activeBusy, projectBusy
                ? PromptRequestModeEnum.Project
                : activeBusy
                    ? PromptRequestModeEnum.Resource
                    : null);
        }

        private void UpdateClipboardRequests()
        {
            var requests = _windowClosing
                ? Array.Empty<DiffClipboardRequestDto>()
                : _imports.Where(item => item.Value.AcceptsClipboard && _packets.ContainsKey(item.Key)
                    && _requestOwners.TryGetValue(item.Key, out var owner) && owner.Closing == false)
                    .Select(item => new DiffClipboardRequestDto(_packets[item.Key].DiffId, _packets[item.Key].LaunchMessage, item.Key))
                    .Concat(_resources.Values.Where(request => request.IsListening && request.Owner.Closing == false)
                        .Select(request => new DiffClipboardRequestDto(request.Id, request.Packet.LaunchMessage))).ToArray();

            _clipboard.SetRequests(requests);
        }

        private void OnClipboardCandidates(IReadOnlyList<DiffClipboardMatchDto> matches)
        {
            ArgumentNullException.ThrowIfNull(matches);
            Dispatcher.UIThread.Post(() =>
            {
                if (_windowClosing || matches.Count == 0 || _clipboard.IsCurrent(matches[0].Generation) == false)
                    return;

                foreach (var match in matches)
                {
                    if (_resources.TryGetValue(match.DiffId, out var resource))
                        resource.Offer(match.Candidates);
                    foreach (var item in _imports)
                        if (_packets.TryGetValue(item.Key, out var packet) && packet.DiffId == match.DiffId
                            && _requestOwners.TryGetValue(item.Key, out var owner) && owner.Closing == false)
                            item.Value.OfferClipboardCandidates(match.DiffId, match.Candidates);
                }
            });
        }

        private void OnClipboardFailure(string category)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_windowClosing == false && _log is { } log)
                    _ = Task.Run(() => log.TryWrite("clipboard-reader", "Clipboard reader stopped: " + category));
            });
        }

        private async Task SetProjectBusyAsync(BrowserView studio, bool busy, bool changesAtRisk)
        {
            try
            {
                await studio.SetProjectBusyAsync(busy, changesAtRisk);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                ShowBrowserError(error.Message);
            }
        }

        private async Task<ResourceLibraryStore> ResourceLibraryAsync(string? studioRoot = null)
        {
            var root = studioRoot
                ?? _workspaceRoot
                ?? throw new InvalidOperationException(
                    "Choose a Game Studio folder first.");

            if (_resourceLibraries.TryGetValue(root, out var library) == false)
            {
                library = await Task.Run(() => new ResourceLibraryStore(Path.Combine(root, "Workspace")));
                _resourceLibraries[root] = library;
            }

            return library;
        }

        private async Task PostResourceAsync()
        {
            var owner = _activeProject;
            var ai = _ai;
            if (owner == null || ai == null || _handoffBusy || _windowClosing || _selection.IsSwitching
                || _providers?.IsSettingsSaving == true || _projectOperation || owner.Closing || _applicationCover.IsBusy
                || owner.Workspace.SelectedMode != PromptRequestModeEnum.Resource
                || _resources.Values.Any(request => ReferenceEquals(request.Agent, ai) && request.IsListening)
                || owner.Requests.Any(item => ReferenceEquals(item.Value.Agent, ai) && _imports.TryGetValue(item.Key, out var active) && active.IsBusy))
                return;

            var input = owner.Workspace.ActiveInput;

            var task = input.Text
                  ?? "";

            if (string.IsNullOrWhiteSpace(task))
                return;

            using var postingTrace = new PostingAttemptTrace(_log
                  ?? Program.ErrorLog, "PostResourceAsync");

            _handoffBusy = true;
            ResourceRequestSession? resource = null;
            _providers?.ClearPostingError();
            UpdatePostControls();

            try
            {
                await ai.BeginFilePreparationAsync();

                postingTrace.Mark("preparation-finished");
                var located = await LocatePostingTargetAsync(ai, postingTrace);
                if (located is not { } target)
                    return;

                var root = _workspaceRoot
                    ?? throw new InvalidOperationException(
                        "Choose a Game Studio folder first.");

                var template = await Task.Run(() => StudioRuntime.ReadText(root, "Agent/Prompt/resource-prompt.txt"));
                var id = "resource-" + Guid.NewGuid().ToString("N");
                var includeScreenshot = _screenshot.IsChecked == true && owner.Files.State.CanExport;
                var contract = await Task.Run(() => ProjectTransfer.CreateResourceInstructions(template, task, id, includeScreenshot));
                var instruction = contract.Instructions;
                if (instruction.Contains("GAMESTUDIO_RESOURCE_BEGIN:" + id, StringComparison.Ordinal) == false
                    || instruction.Contains("GAMESTUDIO_RESOURCE_END:" + id, StringComparison.Ordinal) == false)
                    throw new InvalidDataException(
                        "instruction.txt is missing the complete Resource response bookends.");

                var provider = _providers?.AgentFor(ai)?.Name
                      ?? "Agent";

                var library = await ResourceLibraryAsync();

                resource = new ResourceRequestSession(owner, ai, library, provider, task, instruction, id, _log
                    ?? throw new InvalidOperationException(
                        "The workspace error log is unavailable."));

                if (ReferenceEquals(owner, _activeProject) == false || ReferenceEquals(ai, _ai) == false || owner.Closing || _windowClosing)
                    throw new InvalidOperationException(
                        "The selected game or agent changed. Try the Resource request again.");

                await ai.BeginDiffWatchAsync(resource.Packet);
                _resources.Add(id, resource);
                owner.Activities.BeginForAgent(id, provider, owner.Name.Length == 0
                    ? "Workspace"
                    : owner.Name, task, _providers?.AgentFor(ai));
                var captured = resource;
                resource.ChangedEvt += () => ResourceChanged(captured);
                resource.Start();
                resource = null;

                var transfer = _transfer
                    ?? throw new InvalidOperationException(
                        "Instruction attachment is unavailable.");

                var instructionFile = await Task.Run(() => transfer.PrepareAttachment("instruction.txt", Encoding.UTF8.GetBytes(instruction)));
                var attachments = new List<string> { instructionFile };
                string? screenshotFile = null;

                if (includeScreenshot)
                {
                    var image = await owner.Browser.CaptureScreenshotAsync();
                    var file = await Task.Run(() => transfer.PrepareAttachment("screenshot.png", image));
                    attachments.Add(file);
                    screenshotFile = file;
                }

                if (await ai.PostRequestAsync(attachments, contract.LaunchMessage, target, screenshotFile) == false)
                {
                    ReportPostingRefusal(new PostTargetResultDto(
                        "The Resource prompt was not inserted. Your draft has been kept. Cancel this activity before retrying with the agent's input focused.", "{\"reason\":\"prompt-not-inserted\"}"), postingTrace);

                    return;
                }

                owner.History.RecordTypedPost(task, input, PromptRequestModeEnum.Resource);
                _postingBar.Confirm(PostContentEnum.Resource);
                _providers?.ShowSendReminder(ai);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                if (resource != null && error is not RequestScreenshotException)
                    await resource.DisposeAsync();

                var stillListening = _resources.Values.Any(request => ReferenceEquals(request.Owner, owner)
                    && ReferenceEquals(request.Agent, ai) && request.IsListening);

                _providers?.ShowPostingError(error.Message + (stillListening
                    ? " The resource activity is still listening."
                    : ""));
            }
            finally
            {
                postingTrace.Mark("cleanup-start");
                ai.EndFilePreparation();
                _handoffBusy = false;
                UpdatePostControls();
                postingTrace.Mark("cleanup-finished");
            }
        }

        private void ResourceChanged(ResourceRequestSession resource)
        {
            if (_resources.ContainsKey(resource.Id) == false || _windowClosing || resource.Owner.Closing)
                return;
            UpdatePostControls();
            PublishProjectTabs();
            if (resource.Bundle != null && resource.IsSaving == false && ReferenceEquals(resource.Owner, _activeProject)
                && ReferenceEquals(resource.Agent, _ai) && _resourcePreviewOpen == false && _handoffBusy == false
                && _providers?.IsSettingsSaving != true)
                _ = OpenReadyResourceAsync(resource);
        }

        private async Task HandleResourceActionAsync(ResourceRequestSession resource, ActivityActionEnum action)
        {
            if (action == ActivityActionEnum.SelectAgent)
            {
                _providers?.RestoreBrowserSelection(resource.Agent);
            }
            else if (action is ActivityActionEnum.Cancel or ActivityActionEnum.Dismiss)
            {
                if (resource.IsSaving)
                    return;
                await resource.DisposeAsync();
                _resources.Remove(resource.Id);
                resource.Owner.Activities.SetResourceState(resource.Id, "canceled", "Discarded");
                resource.Owner.Activities.Dismiss(resource.Id);
            }
            else if (action == ActivityActionEnum.PreviewResource)
            {
                if (resource.Bundle != null)
                    await OpenReadyResourceAsync(resource);
                else
                {
                    var status = resource.Owner.Activities.Snapshot().FirstOrDefault(item => item.DiffId == resource.Id)?.Notice
                          ?? "Waiting for the marked Resource reply. Review the agent's conversation and press Send if necessary.";

                    var content = new StackPanel { Spacing = 12 };
                    content.Children.Add(new TextBlock { Text = resource.TaskText, TextWrapping = TextWrapping.Wrap });
                    content.Children.Add(new TextBlock { Text = status, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue });
                    if (resource.IsListening)
                    {
                        var retry = new Button { Content = StudioIcons.Label("Retry this delivery", StudioIcons.Refresh) };
                        retry.Click += (_, _) => { resource.Retry(); retry.IsEnabled = false; };
                        content.Children.Add(retry);
                    }

                    await ReadOnlyDetailsView.ShowAsync(this, "Resource activity", resource.Provider, content, "ResourceStatus", titleIcon: StudioIcons.ResourceTiles);
                }
            }
            UpdatePostControls();
            PublishProjectTabs();
        }

        private void OpenCapturedResource(ProjectSessionView owner, ResourceCaptureSession capture, AgentDefinitionDto agent, BrowserView page)
        {
            owner.ResourceCaptures.Add(capture, OpenCapturedResourceAsync(owner, capture, agent, page));
        }

        private async Task OpenCapturedResourceAsync(ProjectSessionView owner, ResourceCaptureSession capture, AgentDefinitionDto agent, BrowserView page)
        {
            try
            {
                // Freeze page and request identity before download. A later request cannot inherit this capture.
                var pending = _imports.Where(item => capture.CheckForDiff && item.Value.AwaitsCaptureFrom(page)
                    && _requestOwners.GetValueOrDefault(item.Key) == owner && _packets.ContainsKey(item.Key))
                    .ToDictionary(item => item.Key, item => item.Value);

                var requests = pending.Keys.Select(id => new DiffClipboardRequestDto(_packets[id].DiffId, _packets[id].LaunchMessage, id)).ToArray();

                await capture.Ready;
                var matches = await capture.FindDiffsAsync(requests);
                if (_windowClosing || owner.Closing || !_projects.Contains(owner))
                    return;
                if (matches.Count == 1)
                {
                    var match = matches[0];
                    var id = requests.Single(request => request.DiffId == match.DiffId).RequestId;
                    var session = pending[id];
                    if (_imports.GetValueOrDefault(id) == session && session.AwaitsCaptureFrom(page)
                        && session.OfferClipboardCandidates(match.DiffId, match.Candidates))
                        return;
                }

                while (_resourcePreviewOpen && _windowClosing == false && owner.Closing == false)
                    await Task.Delay(100, capture.Cancellation);
                if (_windowClosing || owner.Closing || _projects.Contains(owner) == false)
                    return;
                _resourcePreviewOpen = true;

                try
                {
                    capture.SetProjectName(owner.Name);
                    var result = await ResourcePreviewView.ShowCaptureAsync(this, capture, agent);
                    if (result.Outcome == ResourcePreviewOutcomeEnum.Saved)
                        RefreshResourcePages(owner, capture.Bundle);
                }
                finally
                {
                    _resourcePreviewOpen = false;
                    UpdatePostControls();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("resource-capture", error);
                _providers?.ShowPostingError("Could not capture resource: " + error.Message);
            }
            finally
            {
                try { await capture.DisposeAsync(); }
                catch (Exception error) { _ = _log?.RecordErrorAsync("resource-capture-cleanup", error); }
                owner.ResourceCaptures.Remove(capture);
            }
        }

        private static async Task DrainResourceCapturesAsync(ProjectSessionView owner)
        {
            foreach (var browser in owner.AgentBrowsers.Values)
                browser.StopResourceCapture();
            var captures = owner.ResourceCaptures.ToArray();
            foreach (var capture in captures)
                capture.Key.Cancel();

            await Task.WhenAll(captures.Select(capture => capture.Value));
        }

        private async Task OpenReadyResourceAsync(ResourceRequestSession resource)
        {
            if (_resourcePreviewOpen || resource.Bundle == null || _resources.ContainsKey(resource.Id) == false)
                return;
            _resourcePreviewOpen = true;

            try
            {
                var agent = resource.Owner.Activities.Snapshot().FirstOrDefault(item => item.DiffId == resource.Id)?.Agent;
                var outcome = await ResourcePreviewView.ShowAsync(this, resource.Bundle, resource, agent);
                if (outcome == ResourcePreviewOutcomeEnum.Canceled)
                {
                    await HandleResourceActionAsync(resource, ActivityActionEnum.Cancel);
                }
                else if (outcome == ResourcePreviewOutcomeEnum.Saved)
                {
                    _resources.Remove(resource.Id);
                    resource.Owner.Activities.Dismiss(resource.Id);
                    RefreshResourcePages(resource.Owner, resource.Bundle);

                    await resource.DisposeAsync();
                }
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                _providers?.ShowPostingError("Could not preview the resource: " + error.Message);
            }
            finally
            {
                _resourcePreviewOpen = false;
                UpdatePostControls();
                PublishProjectTabs();
            }
        }

        private async Task ShowResourcePreviewAsync(ResourceBundleDto bundle)
        {
            if (_resourcePreviewOpen || _windowClosing)
                return;
            _resourcePreviewOpen = true;

            var projectName = _activeProject?.Name
                ?? "";

            try
            {
                var library = await ResourceLibraryAsync();
                var catalog = await Task.Run(_agentCatalog.LoadOrCreate);
                var current = bundle;

                while (_windowClosing == false)
                {
                    var entries = await library.ListAsync(projectName, _startupLifetime.Token);

                    current = entries.SingleOrDefault(entry => entry.Id == current.Id
                        && string.Equals(entry.Directory, current.Directory, StringComparison.OrdinalIgnoreCase))
                        ?? throw new IOException("The resource changed or is no longer available. Reopen it from the library.");

                    var matches = catalog.Agents.Where(agent => agent.Name.Equals(current.Agent, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();

                    var agent = matches.Length == 1
                        ? matches[0]
                        : null;

                    var parent = Path.GetDirectoryName(current.Directory);

                    var occupied = entries.Where(entry => string.Equals(Path.GetDirectoryName(entry.Directory), parent, StringComparison.OrdinalIgnoreCase))
                        .Select(entry => entry.Name).ToArray();

                    var result = await ResourcePreviewView.ShowSavedAsync(this, current, agent, occupied, library.IsGlobal(current), library);
                    if (result.Outcome is not (ResourcePreviewOutcomeEnum.RenameRequested or ResourcePreviewOutcomeEnum.DeleteRequested))
                    {
                        var resourceOwner = _projects.FirstOrDefault(project => project.Closing == false && project.Name == current.Scope && project.StartingPoint?.Id == current.Id);
                        if (resourceOwner != null)
                        {
                            resourceOwner.StartingPoint = current;
                            resourceOwner.Workspace.SetCreation(resourceOwner.Files.Engine?.IsCreating == true, true, current);
                        }

                        break;
                    }

                    // ShowSavedAsync has drained its browser/server before filesystem mutation.
                    try
                    {
                        if (result.Outcome == ResourcePreviewOutcomeEnum.DeleteRequested)
                        {
                            await library.DeleteAsync(current, _startupLifetime.Token);
                            break;
                        }

                        current = await library.RenameAsync(current, result.Name
                              ?? "", _startupLifetime.Token);
                    }
                    catch (Exception problem)
                    {
                        _ = _log?.RecordErrorAsync("native-operation", problem, context: "MainWindowView");
                        _providers?.ShowPostingError("Could not update the resource: " + problem.Message);
                    }
                }
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                _providers?.ShowPostingError("Could not preview the resource: " + error.Message);
            }
            finally
            {
                _resourcePreviewOpen = false;

                // Closing the preview can publish new artwork even without a rename or deletion.
                if (_windowClosing == false)
                    RefreshResourcePages();
            }
        }

        private async Task OpenSnapshotsAsync()
        {
            var owner = _activeProject;
            if (owner == null || owner.Closing || _windowClosing || _handoffBusy || _projectOperation
                || _selection.IsSwitching || _applicationCover.IsBusy || owner.Files.Engine == null)
                return;
            var version = ++_snapshotMenuVersion;
            _handoffBusy = true;
            UpdatePostControls();
            _postingBar.SnapshotPicker.SetLoading(true);

            try
            {
                var store = new ProjectSnapshotStore(owner.Files.Engine.Storage);
                var snapshots = await store.ListAsync(_startupLifetime.Token);
                if (version == _snapshotMenuVersion && ReferenceEquals(owner, _activeProject) && _windowClosing == false)
                    _postingBar.SnapshotPicker.Show(owner.Id, snapshots, store);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("snapshot", error, context: "MainWindowView");
                if (version == _snapshotMenuVersion && ReferenceEquals(owner, _activeProject) && _windowClosing == false)
                    _postingBar.SnapshotPicker.ShowError("Could not load snapshots: " + error.Message);
            }
            finally
            {
                if (version == _snapshotMenuVersion)
                    _postingBar.SnapshotPicker.SetLoading(false);
                _handoffBusy = false;
                UpdatePostControls();
            }
        }

        private async Task ViewSnapshotAsync(string projectId, GameSnapshotDto snapshot)
        {
            var owner = _activeProject;
            if (owner == null || owner.Id != projectId || owner.Closing || _windowClosing || _snapshotPreviewOpen
                || _handoffBusy || _selection.IsSwitching || owner.Files.Engine == null)
                return;
            _snapshotPreviewOpen = true;
            var version = _snapshotMenuVersion;

            try
            {
                var store = new ProjectSnapshotStore(owner.Files.Engine.Storage);
                if (await SnapshotPreviewView.ShowAsync(this, snapshot, store) == false)
                    return;

                owner.History.Draft.Collect();

                var snapshots = await store.ListAsync(_startupLifetime.Token);
                if (version == _snapshotMenuVersion && ReferenceEquals(owner, _activeProject) && _windowClosing == false && owner.Closing == false)
                    _postingBar.SnapshotPicker.Show(owner.Id, snapshots, store);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("snapshot", error, context: "MainWindowView");
                if (_windowClosing == false)
                    _providers?.ShowPostingError(error.Message);
            }
            finally
            {
                _snapshotPreviewOpen = false;
            }
        }

        private async Task PostSnapshotAsync(string projectId, GameSnapshotDto? snapshot)
        {
            var owner = _activeProject;
            if (owner == null || owner.Id != projectId || owner.Closing || _windowClosing || _handoffBusy
                || _projectOperation || _selection.IsSwitching || _applicationCover.IsBusy || owner.Files.Engine == null)
                return;

            if (_postingBar.AttachToAgent)
            {
                _postingBar.SnapshotPicker.Reset();
                await PostContentAsync(PostContentEnum.Screenshot, snapshot: snapshot);

                return;
            }

            _handoffBusy = true;
            UpdatePostControls();

            try
            {
                snapshot ??= await owner.Browser.CaptureSavedSnapshotAsync();
                if (owner.Closing == false && _windowClosing == false)
                {
                    await owner.History.Draft.AddSnapAsync(snapshot);
                    _postingBar.SnapshotPicker.Reset();
                    owner.History.Draft.Collect();
                }
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("snapshot-attachment", error, context: "MainWindowView");
                _providers?.ShowPostingError(error.Message);
            }
            finally
            {
                _handoffBusy = false;
                UpdatePostControls();
            }
        }

        private void RefreshResourcePages(ProjectSessionView? owner = null, ResourceBundleDto? saved = null)
        {
            _resourceMenuVersion++;
            _postingBar.ResourcePicker.Reset();
            foreach (var project in _projects.Where(project => project.Closing == false))
            {
                if (ReferenceEquals(project, owner) && saved != null)
                    project.Panels.ShowSavedResource(saved);
                else
                    project.ResourcePane.Invalidate();
                if (project.History.Draft.Items.Any(item => item.Kind == "Resource"))
                    _ = project.History.RefreshResourcesAsync();
            }
        }

        private async Task OpenResourcesAsync()
        {
            var owner = _activeProject;
            if (owner == null || _windowClosing || _handoffBusy || _selection.IsSwitching)
                return;
            var version = ++_resourceMenuVersion;
            _postingBar.ResourcePicker.SetLoading(true);

            try
            {
                var library = await ResourceLibraryAsync();

                var listing = await library.ListWithStatusAsync(owner.Name, _startupLifetime.Token);
                if (version == _resourceMenuVersion && ReferenceEquals(owner, _activeProject) && _windowClosing == false)
                    _postingBar.ResourcePicker.ShowListing(listing);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                if (_windowClosing == false)
                    _providers?.ShowPostingError("Could not read resources: " + error.Message);
            }
            finally
            {
                if (version == _resourceMenuVersion)
                    _postingBar.ResourcePicker.SetLoading(false);
            }
        }

        private async Task<Point?> LocatePostingTargetAsync(BrowserView browser, PostingAttemptTrace trace)
        {
            trace.Mark("lookup-start");
            var result = await browser.FindPostTargetWithTraceAsync(trace);
            trace.Mark("lookup-finished");
            if (result.Target is { } target)
                return target;

            ReportPostingRefusal(result, trace);

            return null;
        }

        private void ReportPostingRefusal(PostTargetResultDto result, PostingAttemptTrace trace)
        {
            _providers?.ShowPostingErrorTimed(result.Message, trace);
            trace.Mark("refusal-presented");

            var log = _log
                  ?? Program.ErrorLog;

            _ = log.RecordAsync("posting-refused", result.Message + "\nComposer detection: " + result.Diagnostic);
        }

        private async Task AttachResourceAsync(ResourceBundleDto bundle)
        {
            var owner = _activeProject;
            if (owner == null || owner.Closing || _handoffBusy || _windowClosing || _selection.IsSwitching)
                return;

            if (_postingBar.AttachToAgent)
            {
                await PostContentAsync(PostContentEnum.Resource, resource: bundle);

                return;
            }

            try
            {
                var library = await ResourceLibraryAsync();
                if (ReferenceEquals(owner, _activeProject) && owner.Closing == false)
                    owner.History.Draft.AddResource(bundle, library.IsGlobal(bundle));
            }
            catch (Exception error)
            {
                _providers?.ShowPostingError(error.Message);
            }
        }

        private async Task PostPlainPromptAsync()
        {
            var owner = _activeProject;
            var ai = _ai;
            if (owner == null || ai == null || owner.Closing || _windowClosing || _handoffBusy || _projectOperation || _selection.IsSwitching
                || _providers?.IsSettingsSaving == true || _applicationCover.IsBusy || SelectedAgentHasProjectWork() || SelectedAgentHasResourceWork())
                return;

            var input = owner.Workspace.InputFor(PromptRequestModeEnum.PromptOnly);

            var instruction = input.Text
                  ?? "";

            var draft = owner.History.Draft;
            var posted = draft.Items;
            if (draft.Change || string.IsNullOrWhiteSpace(instruction) && posted.Count == 0 || _transfer == null)
                return;

            var transfer = _transfer;
            var agent = _providers?.AgentFor(ai);

            var format = AgentDiffFormats.Resolve(agent?.DiffFormat
                ?? AgentDiffFormatEnum.Default);

            using var postingTrace = new PostingAttemptTrace(_log
                  ?? Program.ErrorLog, "PostPlainPromptAsync");

            _postingBar.SetTransferMode(PromptRequestModeEnum.PromptOnly);
            _handoffBusy = true;
            _providers?.ClearPostingError();
            UpdatePostControls();

            try
            {
                var attachments = await draft.PrepareAsync(posted, transfer, () =>
                    transfer.PrepareProjectAttachments(owner.Files.CaptureExportSnapshot()
                        .ProjectAttachments(format == "aider-explicit", agent?.MaxProjectPartBytes)));

                if (attachments == null)
                    return;
                if (attachments.Length > 0)
                {
                    await Task.Run(() => PromptDraftModel.ValidateFiles(attachments));

                    await ai.BeginFilePreparationAsync();
                }

                await Dispatcher.UIThread.InvokeAsync(() => ai.TryUpdateNativeControlPosition(), DispatcherPriority.Background);

                postingTrace.Mark("preparation-finished");
                var located = await LocatePostingTargetAsync(ai, postingTrace);
                if (located is not { } target)
                    return;

                if (ReferenceEquals(owner, _activeProject) == false || ReferenceEquals(ai, _ai) == false || owner.Closing
                    || _windowClosing)
                    throw new InvalidOperationException(
                        "The selected game or agent changed. Choose Ask agent and try again.");

                if (ReferenceEquals(posted, draft.Items) == false)
                    return;
                if (await ai.PostRequestAsync(attachments, instruction, target) == false)
                {
                    ReportPostingRefusal(new PostTargetResultDto(
                        "Click inside the agent’s input area first, then try Ask agent again.", "{\"reason\":\"prompt-not-inserted\"}"), postingTrace);

                    return;
                }

                owner.History.RecordTypedPost(instruction, input, PromptRequestModeEnum.PromptOnly, posted);
                _postingBar.Confirm(PostContentEnum.PromptOnly);
                _providers?.ShowSendReminder(ai);
                ReportStatus("Prompt posted. Review it before pressing Send.");
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");
                _providers?.ShowPostingError(error.Message);

                var diagnostic = error.Message;

                _ = _log?.RecordAsync("prompt-post", diagnostic);
            }
            finally
            {
                postingTrace.Mark("cleanup-start");
                ai.EndFilePreparation();
                _postingBar.SetTransferMode(null);
                _handoffBusy = false;
                UpdatePostControls();
                postingTrace.Mark("cleanup-finished");
            }
        }

        private async Task HandoffProjectAsync(string instruction)
        {
            if (_handoffBusy || _projectOperation || _selection.IsSwitching || _activeProject?.Closing == true || _windowClosing
                || string.IsNullOrWhiteSpace(instruction) && _activeProject?.Workspace is not { IsCreating: true, HasStartingPoint: true }
                || _providers?.IsSettingsSaving == true
                || _resources.Values.Any(request => ReferenceEquals(request.Agent, _ai) && request.IsListening)
                || _ai == null || (_activeProject != null && _activeProject.Requests.Any(item =>
                    ReferenceEquals(item.Value.Agent, _ai) && _imports.TryGetValue(item.Key, out var active) && active.IsBusy)))
                return;

            var owner = _activeProject;
            var ai = _ai;
            var studio = _studio;
            var transfer = _transfer;
            var folder = _workspaceRoot;

            var providerName = _providers?.SelectedProvider
                  ?? "AI";

            if (owner == null || ai == null || studio == null || transfer == null || folder == null)
                return;

            var outgoingFormat = AgentDiffFormats.Resolve(_providers?.AgentFor(ai)?.DiffFormat
                  ?? AgentDiffFormatEnum.Default);

            var maxProjectPartBytes = _providers?.AgentFor(ai)?.MaxProjectPartBytes;

            var activityInstruction = string.IsNullOrWhiteSpace(instruction)
                ? "Create game from " + (owner.StartingPoint?.Name
                    ?? "the starting-point prototype") + "."
                : instruction;

            using var postingTrace = new PostingAttemptTrace(_log
                  ?? Program.ErrorLog, "HandoffProjectAsync");

            _postingBar.SetTransferMode(PromptRequestModeEnum.Project);
            _handoffBusy = true;
            _notice.Clear();
            UpdatePostControls();
            ReportStatus("Preparing project attachments…");
            ProjectPacketDto? packet = null;
            ProjectActivityLease? activityAdmission = null;
            var activityStarted = false;
            var posted = owner.History.Draft.Items;

            try
            {
                if (owner.StorageBusy)
                {
                    await owner.StorageCompletion;
                    if (_windowClosing || owner.Closing || owner != _activeProject || ai != _ai)
                        return;
                }

                var creation = owner.Workspace.IsCreating
                    ? owner.Files.Engine?.Creation
                    : null;

                var extras = await owner.History.Draft.PrepareAsync(posted, transfer, null, creation?.StartingPointResourceId);

                if (extras == null || owner != _activeProject || ai != _ai || owner.Closing || _windowClosing)
                    return;

                activityAdmission = owner.Files.Engine?.AdmitActivity();

                await ai.BeginFilePreparationAsync();

                await Dispatcher.UIThread.InvokeAsync(() => ai.TryUpdateNativeControlPosition(), DispatcherPriority.Background);

                postingTrace.Mark("preparation-finished");
                var located = await LocatePostingTargetAsync(ai, postingTrace);
                if (located is not { } target)
                    return;

                var sourceOwner = owner.Files;

                var sourceTask = Task.Run(() => sourceOwner.CaptureExportSnapshot());
                var source = await sourceTask;
                var corpus = await Task.Run(() => source.Attachment(explicitLines: outgoingFormat == "aider-explicit").CopyBytes());

                var projectAttachments = maxProjectPartBytes.HasValue
                    ? await Task.Run(() => source.ProjectAttachments(outgoingFormat == "aider-explicit", maxProjectPartBytes))
                    : null;

                var projectName = owner.Files.State.Name;

                var agentId = _providers?.SelectedAgentId
                    ?? throw new InvalidOperationException(
                        "Choose an agent before posting.");

                var listenerId = await Task.Run(() => sourceOwner.ListenerId(agentId));

                packet = await Task.Run(() => transfer.PrepareForFormat(corpus, null, instruction, projectName, listenerId,
                    outgoingFormat, creation, projectAttachments, maxProjectPartBytes, extras, source.Inventory));

                var files = packet.Files.ToArray();
                await Task.Run(() => PromptDraftModel.ValidateFiles(files));

                if (owner.ListenerCleanup.TryGetValue(listenerId, out var cleanup))
                {
                    await cleanup;
                    owner.ListenerCleanup.Remove(listenerId);
                }

                // Finish the old watch's cleanup before arming the same stable route again.
                var replaced = owner.Requests.Where(item => ReferenceEquals(item.Value.Agent, ai)
                    && item.Value.Packet.DiffId == listenerId).ToArray();

                foreach (var old in replaced)
                    await old.Value.Completion;

                if (ReferenceEquals(ai, _ai) == false)
                    throw new InvalidOperationException(
                        "The project changed during posting.");

                if (owner != _activeProject || owner.Closing || _windowClosing || ReferenceEquals(posted, owner.History.Draft.Items) == false)
                    return;
                await ai.BeginDiffWatchAsync(packet);
                ReplaceCanceledPair(owner, ai, packet.DiffId);

                if (activityAdmission != null)
                {
                    owner.Files.Engine!.AdoptActivity(packet.ActivityId, activityAdmission);
                    activityAdmission = null;
                }

                owner.Activities.BeginForAgent(packet.ActivityId, providerName, packet.ProjectName, activityInstruction, _providers?.AgentFor(ai));
                StartImport(owner, new ProjectRequestModel(ai, packet, providerName));
                activityStarted = true;

                if (await ai.PostRequestAsync(files, packet.LaunchMessage, target) == false)
                {
                    ReportPostingRefusal(new PostTargetResultDto(
                        "Files were attached, but the prompt could not be inserted. Your instruction has been kept. Cancel this activity before retrying with the agent's input focused.", "{\"reason\":\"prompt-not-inserted\"}"), postingTrace);

                    return;
                }

                if (string.IsNullOrWhiteSpace(instruction) == false)
                    owner.History.RecordTypedPost(instruction, owner.Workspace.ActiveInput, PromptRequestModeEnum.Project, posted);
                _postingBar.Confirm(PostContentEnum.Project);
                _providers?.ShowSendReminder(ai);
                ReportStatus($"Project posted. Review the {files.Length} attachments and prompt before pressing Send.");
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");

                var stillListening = packet != null && _imports.TryGetValue(packet.ActivityId, out var active) && active.IsBusy;

                _providers?.ShowPostingError(error.Message + (stillListening
                    ? " The activity is still listening."
                    : ""));

                var diagnostic = error.Message;

                _ = _log?.RecordAsync("project-handoff", diagnostic, packet?.DiffId, providerName);

                var failedId = packet?.ActivityId
                      ?? "post-" + Guid.NewGuid();

                var projectName = owner.Files.State.Name;

                if (activityStarted == false)
                {
                    if (owner.Activities.Snapshot().Any(item => item.DiffId == failedId) == false)
                        owner.Activities.BeginForAgent(failedId, providerName, projectName, activityInstruction, _providers?.AgentFor(ai));
                    if (packet != null)
                        owner.Activities.SetFeedbackContext(failedId,
                            new ActivityFeedbackContextDto(StudioRuntime.Folders.Root, packet.DiffId, packet.OutgoingFormat, packet.MaxProjectPartBytes, packet.ProjectPartCount, packet.Upload));
                    owner.Activities.SetState(failedId, DiffImportPhaseEnum.Failed, error.Message);
                }

                if (packet != null && activityStarted == false)
                {
                    Debug.WriteLine("Instructions: " + packet.InstructionFile);

                    try
                    {
                        await ai.StopDiffWatchAsync(packet.DiffId);
                    }
                    catch (Exception cleanupError)
                    {
                        _ = _log?.RecordErrorAsync("handoff-watch-cleanup", cleanupError);

                        // A closed or changed page has no active native monitoring loop.
                    }
                }
            }
            finally
            {
                postingTrace.Mark("cleanup-start");
                ai.EndFilePreparation();
                activityAdmission?.Dispose();
                _postingBar.SetTransferMode(null);
                _handoffBusy = false;
                UpdatePostControls();
                postingTrace.Mark("cleanup-finished");
            }
        }

        private void ReplaceCanceledPair(ProjectSessionView owner, BrowserView agent, string listenerId)
        {
            var previous = owner.Requests.Where(item => ReferenceEquals(item.Value.Agent, agent)
                && item.Value.Packet.DiffId == listenerId).ToArray();

            foreach (var item in previous)
            {
                var canceled = owner.Activities.Snapshot().Any(activity => activity.DiffId == item.Key && activity.Phase == "canceled");
                var closed = owner.Activities.Snapshot().Any(activity => activity.DiffId == item.Key) == false;
                if (canceled == false && (closed == false || _imports.TryGetValue(item.Key, out var old) == false || old.IsBusy))
                    continue;

                owner.Activities.Dismiss(item.Key);
                owner.Requests.Remove(item.Key);
                if (_imports.Remove(item.Key, out var session))
                    session.Dispose();
                _packets.Remove(item.Key);
                _requestOwners.Remove(item.Key);
            }
        }

        private async Task PostContentAsync(PostContentEnum kind, string? uid = null,
            GameSnapshotDto? snapshot = null, ResourceBundleDto? resource = null)
        {
            var sourceOwner = _activeProject;
            var ai = _ai;
            var transfer = _transfer;

            if (sourceOwner == null || ai == null || transfer == null || _handoffBusy
                || _applicationCover.IsBusy || SelectedAgentHasProjectWork() || SelectedAgentHasResourceWork()
                || _providers?.IsSettingsSaving == true || _projectOperation || _selection.IsSwitching || _activeProject?.Closing == true || _windowClosing)
                return;

            using var postingTrace = new PostingAttemptTrace(_log
                  ?? Program.ErrorLog, "PostContentAsync");

            _handoffBusy = true;
            _providers?.ClearPostingError();
            UpdatePostControls();

            var uploadPartBytes = _providers?.AgentFor(ai)?.MaxProjectPartBytes;

            var uploadFormat = AgentDiffFormats.Resolve(_providers?.AgentFor(ai)?.DiffFormat
                ?? AgentDiffFormatEnum.Default);

            try
            {
                await ai.BeginFilePreparationAsync();

                postingTrace.Mark("preparation-finished");
                var located = await LocatePostingTargetAsync(ai, postingTrace);
                if (located is not { } target)
                    return;

                if (ReferenceEquals(sourceOwner, _activeProject) == false || ReferenceEquals(ai, _ai) == false || sourceOwner.Closing || _windowClosing)
                    throw new InvalidOperationException("The selected game or agent changed. Choose the attachment again.");

                if (kind == PostContentEnum.Resource)
                {
                    ArgumentNullException.ThrowIfNull(resource);
                    var paths = resource.Files.Select(file => file.Path).ToArray();
                    await Task.Run(() => PromptDraftModel.ValidateFiles(paths));

                    await ai.PostFilesAsync(paths, target);
                }
                else if (kind == PostContentEnum.Screenshot)
                {
                    var store = sourceOwner.History.Draft.Snapshots?.Invoke()
                        ?? throw new InvalidOperationException("Open a game first.");

                    snapshot ??= await sourceOwner.Browser.CaptureSavedSnapshotAsync();
                    var bytes = await Task.Run(() => store.ReadAsync(snapshot));
                    var file = await Task.Run(() => transfer.PrepareAttachment("screenshot.png", bytes));
                    await ai.PostFilesAsync(new[] { file }, target);
                }
                else if (kind is PostContentEnum.Game or PostContentEnum.Source)
                {
                    var files = sourceOwner.Files;

                    var format = uploadFormat;

                    if (kind == PostContentEnum.Game)
                    {
                        var maxPartBytes = uploadPartBytes;
                        var attachments = await Task.Run(() => files.CaptureExportSnapshot().ProjectAttachments(format == "aider-explicit", maxPartBytes));
                        var prepared = await Task.Run(() => transfer.PrepareProjectAttachments(attachments));
                        await ai.PostFilesAsync(prepared, target);
                    }
                    else
                    {
                        var bytes = await Task.Run(() => files.CaptureExport(uid
                            ?? throw new ArgumentException("Choose a source document first."), format));

                        var file = await Task.Run(() => transfer.PrepareSourceAttachment(bytes));
                        await ai.PostFilesAsync(new[] { file }, target);
                    }
                }


                _providers?.ShowSendReminder(ai);
                _postingBar.Confirm(kind);
            }
            catch (Exception error)
            {
                _ = _log?.RecordErrorAsync("native-operation", error, context: "MainWindowView");

                var diagnostic = error.Message;

                _ = _log?.RecordAsync("post-content", diagnostic, provider: _providers?.SelectedProvider);
                _providers?.ShowPostingError(error.Message);
            }
            finally
            {
                postingTrace.Mark("cleanup-start");
                ai.EndFilePreparation();
                _handoffBusy = false;
                UpdatePostControls();
                postingTrace.Mark("cleanup-finished");
            }
        }
    }
}
