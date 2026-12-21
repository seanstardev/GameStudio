using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Diagnostics;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Coordinates the browser tabs and agent selection for a game.</summary>
    internal sealed class AiBrowserTabsView : Grid
    {
        private readonly Grid _pages = new();
        private readonly AgentRecoveryView _recovery;

        private readonly Popup _fullscreenHint = new()
        {
            Placement = PlacementMode.AnchorAndGravity, PlacementAnchor = PopupAnchor.Top,
            PlacementGravity = PopupGravity.Bottom, VerticalOffset = 16,
            Child = new Border
            {
                Background = StudioTheme.Brush("#152638"), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 10),
                Child = new TextBlock { Text = "Press Esc to exit fullscreen", Foreground = Brushes.White }
            }
        };

        private readonly DispatcherTimer _fullscreenHintTimer = new() { Interval = TimeSpan.FromSeconds(3) };
        private readonly Button _browserFullscreen;
        private readonly ContentControl _promptPanel = new();
        private readonly Grid _composer = new() { RowDefinitions = new RowDefinitions("Auto,*") };
        private readonly StudioSplitterView _promptDivider = new(GridResizeDirection.Rows);
        private PromptWorkspaceView? _promptWorkspace;
        private IDisposable? _composerHeightBinding;
        private RowDefinition? _sharedComposerRow;
        private readonly SendReminderView _sendReminder = new();
        private readonly PostNoticeView _postingNotice = new();
        private readonly AppClickMonitor _postingClicks = new();
        private readonly Popup _noticePopup = new() { Placement = PlacementMode.AnchorAndGravity, PlacementAnchor = PopupAnchor.BottomLeft, PlacementGravity = PopupGravity.TopRight, IsLightDismissEnabled = false, IsHitTestVisible = false };
        private readonly AgentButtonStripView _agentStrip = new();
        private readonly WrapPanel _buttonPanel;
        private readonly Grid _navigation;
        private readonly Control _postingBar;
        private readonly List<ProviderFaviconView> _favicons = new();
        private readonly Dictionary<string, BusyIndicatorView> _indicators = new();
        private readonly Dictionary<string, SleepIndicatorView> _sleepIndicators = new();
        private readonly Dictionary<string, DateTimeOffset> _wakeTimes = new(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer _wakeTimer = new() { Interval = TimeSpan.FromSeconds(10) };
        private readonly AppSettings _agentSettings;
        private readonly HashSet<BrowserView> _awaiting = new();
        private readonly CancellationTokenSource _faviconLifetime = new();
        private readonly AgentCatalogStore _store;

        private readonly HttpClient _faviconClient = new(new HttpClientHandler
        {
            UseCookies = false,
            MaxConnectionsPerServer = 2,
            AutomaticDecompression = DecompressionMethods.All
        }) { Timeout = TimeSpan.FromSeconds(6) };

        private Dictionary<string, BrowserView> _browsers = new();
        private ResourceLibraryStore? _captureLibrary;
        public event Action<ProjectSessionView, ResourceCaptureSession, AgentDefinitionDto, BrowserView>? ResourceCapturedEvt;

        public void ConfigureResourceCapture(ResourceLibraryStore library)
        {
            ArgumentNullException.ThrowIfNull(library);
            _captureLibrary = library;
            foreach (var project in _projectSessions)
                foreach (var entry in project.AgentBrowsers)
                    ConfigureCapture(entry.Value, project, _catalog.Agents.First(agent => agent.Id == entry.Key));
        }

        public void SetResourceMode(ProjectSessionView owner, bool enabled)
        {
            ArgumentNullException.ThrowIfNull(owner);
            foreach (var browser in owner.AgentBrowsers.Values)
                browser.SetResourceMode(enabled);
        }

        private void ConfigureCapture(BrowserView browser, ProjectSessionView owner, AgentDefinitionDto agent)
        {
            if (_captureLibrary == null)
                return;
            browser.ConfigureResourceCapture(_captureLibrary, owner.Name, agent.Name, owner.ResourceMode);
        }

        private readonly HashSet<ProjectSessionView> _projectSessions = new();
        private readonly bool _projectScoped;
        private ProjectSessionView? _project;
        private string _fallbackAgentId = "";

        private readonly StudioCaptionView _emptyPage = new()
        {
            Text = "", Foreground = Brushes.LightSlateGray,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };

        private readonly Dictionary<string, Button> _buttons = new();
        private readonly Button _settings;
        private AgentCatalogDto _catalog;
        public event Action? UploadPreviewRequestedEvt;
        public bool IsAgentSettingsOpen
            => _manager != null;

        public void SetUploadPreview(GameStudio.Engine.SourceExportDto? source, string? name)
            => _manager?.SetUploadPreview(source, name);

        public void SetUploadPreviewError(string? name, string message)
            => _manager?.SetUploadPreviewError(name, message);

        private AgentManagerView? _manager;
        private GameDialogView? _managerDialog;

        private string? _loadError;
        private Task _saveTask = Task.CompletedTask;
        private Task _selectionSaveTask = Task.CompletedTask;
        private string _selectedId = "";
        private bool _handoffBusy;
        private bool _configurationBusy;
        private bool _managerAfterHandoff;
        private string? _managerAgentAfterHandoff;
        private bool _occluded;
        private bool _closed;
        private bool _applicationFullscreen;
        private bool _workspaceReady;
        private bool _browserPresentationFullscreen;

        private bool CanUseGame
            => _projectScoped == false || (_workspaceReady && _project is { Closing: false, Name.Length: > 0 });

        public event Action? SelectionChangedEvt;
        public event Action? ResourcePreferenceChangedEvt;
        public event Func<IReadOnlyList<string>, Task<bool>>? CancelAgentActivitiesRequestedEvt;

        public Window? SettingsOverlay
            => _managerDialog;

        public bool IsSettingsSaving
            => _saveTask.IsCompleted == false;

        public event Action<bool>? FullscreenRequestedEvt;
        public event Action? ApplicationEscapeRequestedEvt;
        public Control FullscreenBrowser
            => _pages;
        public IReadOnlyList<Control> FullscreenChrome
            => new Control[] { _navigation, _composer, _promptDivider };
        public event Action<string>? FailedEvt;
        public event Action<Exception>? DiagnosticErrorEvt;
        public string SelectedProvider
            => _catalog.Agents.FirstOrDefault(agent => agent.Id == _selectedId)?.Name
                ?? "";

        public BrowserView? ActiveBrowser
            => _browsers.GetValueOrDefault(_selectedId);

        public bool SelectedAgentPrefersResources
            => _catalog.Agents.Any(agent => agent.Id == _selectedId && agent.PreferForResources);

        public string SelectedAgentId
            => _selectedId;

        public AgentDefinitionDto? AgentFor(BrowserView browser)
        {
            ArgumentNullException.ThrowIfNull(browser);
            foreach (var pair in AllEntries())
                if (ReferenceEquals(pair.Value, browser))
                    return _catalog.Agents.FirstOrDefault(agent => agent.Id == pair.Key);

            return null;
        }

        public AiBrowserTabsView(Control postingBar)
            : this(postingBar, new AgentCatalogStore(StudioRuntime.Folders.Workspace))
        {
        }

        public AiBrowserTabsView(Control postingBar, AgentCatalogStore store)
            : this(postingBar, store, new AppSettings(StudioRuntime.Folders.Workspace))
        {
        }

        public AiBrowserTabsView(Control postingBar, AgentCatalogStore store, AppSettings settings)
            : this(postingBar, store, settings, null, null, null)
        {
        }

        private AiBrowserTabsView(Control postingBar, AgentCatalogStore store, AppSettings settings,
            AgentCatalogDto? initialCatalog, IReadOnlyDictionary<string, DateTimeOffset>? initialAvailability, string? initialSelection, bool projectScoped = false)
        {
            ArgumentNullException.ThrowIfNull(postingBar);
            ArgumentNullException.ThrowIfNull(store);
            _buttonPanel = _agentStrip.Buttons;
            _projectScoped = projectScoped;
            _pages.Children.Add(_emptyPage);
            _recovery = new AgentRecoveryView(() => ReloadPage(_selectedId));
            _pages.Children.Add(_recovery);
            _postingBar = postingBar;
            _store = store;

            _agentSettings = settings
                ?? throw new ArgumentNullException(nameof(settings));

            LogicalChildren.Add(_sendReminder);
            LogicalChildren.Add(_fullscreenHint);
            _fullscreenHintTimer.Tick += (_, _) => HideFullscreenHint();
            LogicalChildren.Add(_noticePopup);
            _noticePopup.Child = _postingNotice;

            _postingNotice.ClearedEvt += () =>
            {
                _postingClicks.Stop();
                _noticePopup.IsOpen = false;
            };

            _postingClicks.LeftClickEvt += _postingNotice.Clear;
            var noticeHost = (IPopupHostProvider)_noticePopup;

            noticeHost.PopupHostChanged += host =>
            {
                if (host != null)
                    host.IsHitTestVisible = false;
            };

            _pages.SizeChanged += (_, _) => Dispatcher.UIThread.Post(PositionPostingNotice, DispatcherPriority.Loaded);
            _sendReminder.FailedEvt += message => FailedEvt?.Invoke(message);
            base.DetachedFromVisualTree += (_, _) => HideTransientOverlays();

            try
            {
                _catalog = initialCatalog
                    ?? _store.LoadOrCreate();
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                _catalog = new AgentCatalogDto(Array.Empty<AgentDefinitionDto>(), Array.Empty<string>());
                _loadError = "Could not load agents.xml: " + error.Message + " Saving keeps a .bak copy.";
            }

            try
            {
                foreach (var entry in initialAvailability
                    ?? _agentSettings.LoadAgentAvailability())
                    if (_catalog.Agents.Any(agent => string.Equals(agent.Id, entry.Key, StringComparison.OrdinalIgnoreCase)))
                        _wakeTimes.Add(entry.Key, entry.Value);
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);

                _loadError = (_loadError
                    ?? "") + " Could not load agent availability: " + error.Message;
            }
            _wakeTimer.Tick += (_, _) => UpdateAgentStatus();
            base.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(UpdateAgentStatus, DispatcherPriority.Loaded);
            base.DetachedFromVisualTree += (_, _) => _wakeTimer.Stop();

            base.RowDefinitions = ComposerLayoutStyle.CreateRows(true);
            _promptPanel.IsVisible = false;
            _settings = StudioIcons.RoundButton(StudioIcons.Gear, "Manage agents, order and tags");
            _settings.Content = StudioIcons.Create(StudioIcons.Gear, Brushes.LightSteelBlue, 22);
            _settings.Click += (_, _) => OpenManager();
            _browserFullscreen = StudioIcons.RoundButton(StudioIcons.Expand, "Fullscreen agent browser");
            _browserFullscreen.Click += (_, _) => FullscreenRequestedEvt?.Invoke(true);

            _navigation = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                ColumnSpacing = 10,
                Margin = new Thickness(10, 8)
            };

            _settings.VerticalAlignment = VerticalAlignment.Center;
            _browserFullscreen.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_browserFullscreen, 2);
            _navigation.Children.Add(_settings);
            _navigation.Children.Add(_browserFullscreen);
            Grid.SetColumn(_agentStrip, 1);
            _navigation.Children.Add(_agentStrip);
            Grid.SetRow(_promptPanel, 1);
            _composer.Children.Add(_promptPanel);
            Grid.SetRow(_composer, 3);
            base.Children.Add(_composer);
            Grid.SetRow(_navigation, 0);
            base.Children.Add(_navigation);
            Grid.SetRow(_pages, 1);
            base.Children.Add(_pages);
            Grid.SetRow(_promptDivider, 2);
            base.Children.Add(_promptDivider);
            base.SizeChanged += (_, _) => UpdatePromptHeightLimit();
            _navigation.SizeChanged += (_, _) => UpdatePromptHeightLimit();
            postingBar.SizeChanged += (_, _) => UpdatePromptHeightLimit();

            base.RowDefinitions[3].PropertyChanged += (_, args) =>
            {
                if (args.Property == RowDefinition.HeightProperty)
                    UpdatePromptHeightLimit();
            };

            RenderButtons();

            var remembered = initialSelection;
            if (initialCatalog == null)
            {
                try
                {
                    remembered = _agentSettings.LoadLastAgent();
                }
                catch (Exception error)
                {
                    DiagnosticErrorEvt?.Invoke(error);

                    _loadError = (_loadError
                        ?? "") + " Could not restore the selected agent: " + error.Message;
                }
            }

            var firstId = _catalog.Agents.FirstOrDefault(agent => agent.Id == remembered && agent.Disabled == false)?.Id
                ?? _catalog.Agents.FirstOrDefault(agent => agent.Disabled == false)?.Id
                ?? "";

            Select(firstId);
            _fallbackAgentId = _selectedId;
        }

        private IEnumerable<KeyValuePair<string, BrowserView>> AllEntries()
            => _projectScoped
                ? _projectSessions.SelectMany(project => project.AgentBrowsers)
                : _browsers;

        public void BindProject(ProjectSessionView project)
        {
            ArgumentNullException.ThrowIfNull(project);
            if (_projectScoped == false)
            {
                if (project.LastAgentId is { } standaloneSelection
                    && _catalog.Agents.Any(agent => agent.Id == standaloneSelection && agent.Disabled == false))
                    Select(standaloneSelection, true);

                return;
            }
            if (project.Closing || _closed)
                throw new InvalidOperationException(
                    "The game is closing.");

            _projectSessions.Add(project);
            _project = project;
            _browsers = project.AgentBrowsers;
            var remembered = project.LastAgentId;

            var selected = _catalog.Agents.FirstOrDefault(agent => agent.Disabled == false && agent.Id == remembered)
                ?? _catalog.Agents.FirstOrDefault(agent => agent.Disabled == false && agent.Id == _fallbackAgentId)
                ?? _catalog.Agents.FirstOrDefault(agent => agent.Disabled == false);

            Select(selected?.Id
                ?? "", true);
        }

        public void ForgetProject(ProjectSessionView project)
        {
            ArgumentNullException.ThrowIfNull(project);
            if (_projectScoped == false)
                return;
            if (ReferenceEquals(_project, project))
            {
                _project = null;
                _browsers = new Dictionary<string, BrowserView>();
                SetWorkspaceReady(false);
                _composerHeightBinding?.Dispose();
                _composerHeightBinding = null;
                _sharedComposerRow = null;
                _promptWorkspace?.SetToolbar(null);
                _promptPanel.Content = null;
                _promptWorkspace = null;
            }
            foreach (var browser in project.AgentBrowsers.Values)
            {
                _awaiting.Remove(browser);
                browser.CloseBrowser();
                _pages.Children.Remove(browser);
            }
            project.AgentBrowsers.Clear();
            _projectSessions.Remove(project);
            UpdateVisibility();
        }

        public void SetBrowserPresentation(bool fullscreen)
        {
            _browserPresentationFullscreen = fullscreen;
            UpdatePromptHeightLimit();
            HideFullscreenHint();
            ActiveBrowser?.SetNativePresentation(fullscreen);
            if (fullscreen)
            {
                _fullscreenHint.PlacementTarget = _pages;
                _fullscreenHint.IsOpen = true;
                _fullscreenHintTimer.Start();
            }
        }

        private void HideFullscreenHint()
        {
            _fullscreenHintTimer.Stop();
            _fullscreenHint.IsOpen = false;
            _fullscreenHint.PlacementTarget = null;
        }

        public void SetApplicationFullscreen(bool fullscreen)
        {
            _applicationFullscreen = fullscreen;
            foreach (var browser in AllEntries().Select(pair => pair.Value).Distinct())
                browser.SetApplicationFullscreen(fullscreen);
        }

        public void SetPromptWorkspace(PromptWorkspaceView workspace)
        {
            ArgumentNullException.ThrowIfNull(workspace);
            if (ReferenceEquals(_promptWorkspace, workspace))
                return;

            _composerHeightBinding?.Dispose();
            _composerHeightBinding = null;
            _sharedComposerRow = null;
            if (_promptWorkspace != null)
                _promptWorkspace.PanelHeight = base.RowDefinitions[3].Height;
            _promptWorkspace?.SetToolbar(null);
            _promptPanel.Content = null;
            workspace.SetToolbar(_postingBar);
            _promptWorkspace = workspace;
            _promptPanel.Content = workspace;
            _promptPanel.IsVisible = true;
            base.RowDefinitions[3].Height = workspace.PanelHeight;
            UpdatePromptHeightLimit();
        }

        public void BindComposerHeight(RowDefinition shared)
        {
            ArgumentNullException.ThrowIfNull(shared);
            _composerHeightBinding?.Dispose();
            _sharedComposerRow = shared;
            if (shared.Height.IsAbsolute == false)
            {
                var available = base.Bounds.Height - _navigation.DesiredSize.Height - ComposerLayoutStyle.DividerHeight;
                shared.Height = new GridLength(Math.Max(ComposerLayoutStyle.LowerMinimumHeight, available * ComposerLayoutStyle.DefaultLowerShare));
            }

            _composerHeightBinding = base.RowDefinitions[3].Bind(RowDefinition.HeightProperty, new Binding
            {
                Source = shared, Path = nameof(RowDefinition.Height), Mode = BindingMode.TwoWay
            });

            UpdatePromptHeightLimit();
        }

        public bool PromptVisible
            => CanUseGame && _composer.IsEffectivelyVisible;

        private void UpdatePromptHeightLimit()
        {
            var visible = CanUseGame && _browserPresentationFullscreen == false;
            _composer.IsVisible = visible;
            _promptDivider.IsVisible = visible;

            base.RowDefinitions[2].Height = new GridLength(visible
                ? ComposerLayoutStyle.DividerHeight
                : 0);

            if (visible == false)
            {
                base.RowDefinitions[3].MinHeight = 0;
                base.RowDefinitions[3].MaxHeight = 0;

                return;
            }

            var margin = ComposerLayoutStyle.PromptMargin;

            var minimum = Math.Max(ComposerLayoutStyle.LowerMinimumHeight,
                ComposerLayoutStyle.PromptMinimumHeight + margin.Top + margin.Bottom);

            var maximum = Math.Max(minimum, base.Bounds.Height - _navigation.DesiredSize.Height
                - ComposerLayoutStyle.BrowserMinimumHeight - ComposerLayoutStyle.DividerHeight);

            base.RowDefinitions[3].MinHeight = minimum;
            base.RowDefinitions[3].MaxHeight = maximum;
            if (_sharedComposerRow != null)
            {
                _sharedComposerRow.MinHeight = minimum;
                _sharedComposerRow.MaxHeight = maximum;
            }
            var height = base.RowDefinitions[3].Height;
            if (height.IsAbsolute && height.Value > maximum)
                base.RowDefinitions[3].SetCurrentValue(RowDefinition.HeightProperty, new GridLength(maximum));
        }

        public static async Task<AiBrowserTabsView> CreateAsync(Control postingBar, AgentCatalogStore store, AppSettings settings, bool projectScoped = false)
        {
            ArgumentNullException.ThrowIfNull(postingBar);
            ArgumentNullException.ThrowIfNull(store);
            ArgumentNullException.ThrowIfNull(settings);
            Dispatcher.UIThread.VerifyAccess();

            var data = await Task.Run(() =>
            {
                AgentCatalogDto catalog;
                string? error = null;

                try
                {
                    catalog = store.LoadOrCreate();
                }
                catch (Exception failure)
                {
                    catalog = new AgentCatalogDto(Array.Empty<AgentDefinitionDto>(), Array.Empty<string>());
                    error = "Could not read agents.xml: " + failure.Message;
                }
                IReadOnlyDictionary<string, DateTimeOffset> availability;

                try
                {
                    availability = settings.LoadAgentAvailability();
                }
                catch (Exception failure)
                {
                    availability = new Dictionary<string, DateTimeOffset>();

                    error = (error
                        ?? "") + " Could not read agent availability: " + failure.Message;
                }
                string? selected = null;

                try
                {
                    selected = settings.LoadLastAgent();
                }
                catch (Exception failure)
                {
                    error = (error
                        ?? "") + " Could not restore the selected agent: " + failure.Message;
                }

                return (catalog, availability, selected, error);
            });

            var view = new AiBrowserTabsView(postingBar, store, settings, data.catalog, data.availability, data.selected, projectScoped);
            view._loadError = data.error;
            return view;
        }

        public void SetOccluded(bool occluded)
        {
            if (occluded)
                HideTransientOverlays();
            _occluded = occluded;
            UpdateVisibility();
        }

        public void SetHandoffBusy(bool busy)
        {
            if (_handoffBusy == busy)
                return;

            _handoffBusy = busy;
            RefreshRecovery();
            UpdateAgentButtons();
            if (busy == false && _managerAfterHandoff)
            {
                var agentId = _managerAgentAfterHandoff;
                _managerAfterHandoff = false;
                _managerAgentAfterHandoff = null;
                OpenManagerForAgent(agentId);
            }
        }

        public void SetConfigurationBusy(bool busy)
        {
            if (_configurationBusy == busy)
                return;

            _configurationBusy = busy;
            _settings.IsEnabled = true;
            ToolTip.SetTip(_settings, "Manage agents, order and tags");
        }

        public void SetAwaiting(IReadOnlyList<BrowserView> browsers)
        {
            ArgumentNullException.ThrowIfNull(browsers);
            _awaiting.Clear();
            foreach (var browser in browsers)
                _awaiting.Add(browser);

            foreach (var browser in AllEntries().Select(pair => pair.Value))
                browser.SetAgentWorking(_awaiting.Contains(browser));

            UpdateAgentStatus();
        }

        public bool RestoreSelection(string? id)
        {
            if (id == null || _catalog.Agents.Any(agent => agent.Id == id && agent.Disabled == false) == false)
                return false;
            if (_selectedId != id)
                Select(id);
            return _selectedId == id;
        }

        public bool RestoreBrowserSelection(BrowserView browser)
        {
            ArgumentNullException.ThrowIfNull(browser);
            var id = _browsers.FirstOrDefault(item => ReferenceEquals(item.Value, browser)).Key;

            return RestoreSelection(id);
        }

        public async Task WaitForSettingsAsync()
        {
            await _saveTask;

            await _selectionSaveTask;
        }

        public void ShowPostingError(string message)
            => ShowPostingNotice(message, null);

        public void ShowPostingErrorTimed(string message, PostingAttemptTrace trace)
        {
            ArgumentNullException.ThrowIfNull(trace);
            ShowPostingNotice(message, trace);
        }

        private void ShowPostingNotice(string message, PostingAttemptTrace? trace)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            if (_closed || _occluded || _manager != null || ActiveBrowser is not { } browser)
                return;

            _sendReminder.Hide();
            _noticePopup.PlacementTarget = browser;
            PositionPostingNotice();
            trace?.Mark("warning-positioned");
            _postingNotice.Show(message);
            _noticePopup.IsOpen = true;
            trace?.Mark("warning-popup-opened");
            if (_postingClicks.Start() == false)
                FailedEvt?.Invoke("Posting notice could not observe application clicks.");
            trace?.Mark("warning-hook-installed");
        }

        public void ClearPostingError()
        {
            _postingNotice.Clear();
            _noticePopup.IsOpen = false;
            _noticePopup.PlacementTarget = null;
        }

        public void HideTransientOverlays()
        {
            HideFullscreenHint();
            foreach (var button in _buttons.Values)
                ToolTip.SetIsOpen(button, false);
            _sendReminder.Hide();
            ClearPostingError();
        }

        private void PositionPostingNotice()
        {
            if (_noticePopup.PlacementTarget is not Control browser)
                return;

            _postingNotice.Width = Math.Max(1, browser.Bounds.Width - 16);
            _noticePopup.PlacementRect = new Rect(8, Math.Max(0, browser.Bounds.Height - 9), 1, 1);
        }

        public void ShowSendReminder(BrowserView browser)
        {
            ArgumentNullException.ThrowIfNull(browser);

            try
            {
                if (_closed == false && _occluded == false && _manager == null && ReferenceEquals(ActiveBrowser, browser)
                    && TopLevel.GetTopLevel(browser) is Window { IsActive: true, WindowState: not WindowState.Minimized })
                    _sendReminder.Show(browser);
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                HideTransientOverlays();
                FailedEvt?.Invoke("Could not display the Click Send reminder: " + error.Message);
            }
        }

        public void CloseBrowsers()
        {
            if (_closed)
                return;

            CloseManager();
            SetBrowserPresentation(false);
            _closed = true;
            _composerHeightBinding?.Dispose();
            _composerHeightBinding = null;
            _sharedComposerRow = null;
            _promptPanel.Content = null;
            _promptWorkspace = null;
            HideTransientOverlays();
            _postingClicks.Dispose();
            foreach (var button in _buttons.Values)
                ToolTip.SetTip(button, null);
            _wakeTimer.Stop();
            foreach (var indicator in _sleepIndicators.Values)
                indicator.SetActive(false);
            _faviconLifetime.Cancel();
            _faviconLifetime.Dispose();
            _faviconClient.Dispose();
            foreach (var favicon in _favicons)
                favicon.Dispose();

            foreach (var indicator in _indicators.Values)
                indicator.SetActive(false);

            _favicons.Clear();
            foreach (var browser in AllEntries().Select(pair => pair.Value).ToArray())
                browser.CloseBrowser();
            foreach (var project in _projectSessions)
                project.AgentBrowsers.Clear();
            _projectSessions.Clear();
            _project = null;
            _awaiting.Clear();
            _browsers.Clear();
            _pages.Children.Clear();
        }

        private void ClearButtons()
        {
            foreach (var button in _buttons.Values)
            {
                ToolTip.SetIsOpen(button, false);
                ToolTip.SetTip(button, null);
            }
            foreach (var indicator in _sleepIndicators.Values)
                indicator.SetActive(false);
            _sleepIndicators.Clear();
            foreach (var favicon in _favicons)
                favicon.Dispose();

            foreach (var indicator in _indicators.Values)
                indicator.SetActive(false);

            _favicons.Clear();
            _indicators.Clear();
            _buttons.Clear();
            _buttonPanel.Children.Clear();
            _wakeTimer.Stop();
        }

        private void RenderButtons()
        {
            ClearButtons();
            if (CanUseGame == false)
                return;

            foreach (var agent in _catalog.Agents.Where(agent => agent.Disabled == false))
            {
                var iconUri = agent.IconSource == "favicon"
                    ? null
                    : new Uri(agent.IconSource);

                var favicon = new ProviderFaviconView(_faviconClient, new Uri(agent.Url), _faviconLifetime.Token, iconUri);
                _favicons.Add(favicon);
                var indicator = new BusyIndicatorView();
                _indicators.Add(agent.Id, indicator);
                var sleeping = new SleepIndicatorView();
                _sleepIndicators.Add(agent.Id, sleeping);
                var button = AgentButtonStripView.CreateButton(agent, favicon, indicator, sleeping);
                button.IsEnabled = _handoffBusy == false;

                var profileTip = new ToolTip { Content = agent.Name, MaxWidth = 400 };
                ToolTip.SetTip(button, profileTip);

                ToolTip.AddToolTipOpeningHandler(button, (_, args) =>
                {
                    var current = _catalog.Agents.FirstOrDefault(item => item.Id == agent.Id);
                    if (_closed || current == null)
                    {
                        args.Handled = true;

                        return;
                    }
                    if (profileTip.Content is not AgentToolTipView profile)
                    {
                        profile = new AgentToolTipView(current, favicon);
                        profileTip.Content = profile;
                    }
                    var count = AllEntries().Count(entry => entry.Key == agent.Id && _awaiting.Contains(entry.Value));
                    profile.Update(current, _wakeTimes.TryGetValue(agent.Id, out var wakeAt)
                        ? wakeAt
                        : null, count, DateTimeOffset.UtcNow);
                });
                Avalonia.Automation.AutomationProperties.SetName(button, agent.Name);

                button.Click += (_, _) =>
                {
                    if (CanUseGame && _handoffBusy == false)
                        Select(agent.Id);
                };

                _buttons.Add(agent.Id, button);
                _buttonPanel.Children.Add(button);
            }

            if (_buttons.Count == 0)
                _buttonPanel.Children.Add(new TextBlock { Text = "No enabled agents · open settings to enable one", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSlateGray });

            SetAwaiting(_awaiting.ToArray());
        }

        private bool CanChangeSleep(string id)
        {
            return CanUseGame && _closed == false && _handoffBusy == false && _saveTask.IsCompleted
                && _catalog.Agents.Any(agent => agent.Id == id && agent.Disabled == false);
        }

        private ContextMenu SleepMenu(string id)
        {
            var menu = new ContextMenu();

            var refresh = new MenuItem
            {
                Header = "Reload page", Icon = StudioIcons.Create(StudioIcons.Refresh, Brushes.LightSlateGray, 14),
                IsEnabled = CanReloadPage(id)
            };

            refresh.Click += (_, _) => ReloadPage(id);

            var items = new List<Control> { new MenuItem { Header = "Tokens exhausted · sleep for", IsEnabled = false } };
            items.Add(DurationMenu("Hours", "hour", 12, TimeSpan.FromHours(1)));
            items.Add(DurationMenu("Days", "day", 7, TimeSpan.FromDays(1)));
            items.Add(DurationMenu("Weeks", "week", 12, TimeSpan.FromDays(7)));
            var indefinite = new MenuItem { Header = "Indefinitely" };
            indefinite.Click += (_, _) => BeginSleepChange(id, DateTimeOffset.UtcNow.AddYears(1));
            items.Add(indefinite);
            items.Add(new Separator());
            var awake = new MenuItem { Header = "Wake agent", Icon = StudioIcons.CreateAwake() };
            awake.Click += (_, _) => BeginSleepChange(id, null);
            items.Add(awake);

            var availability = new MenuItem
            {
                Header = "Availability", Icon = StudioIcons.Create(StudioIcons.PocketWatch, Brushes.LightSlateGray, 14),
                IsEnabled = CanChangeSleep(id), ItemsSource = items
            };

            if (availability.IsEnabled == false)
                ToolTip.SetTip(availability, "Availability is shared across games. Wait for the current transfer or settings save to finish.");

            var settings = new MenuItem
            {
                Header = "Settings", Icon = StudioIcons.Create(StudioIcons.Agent, Brushes.LightSlateGray, 14)
            };

            settings.Click += (_, _) =>
            {
                menu.Close();
                OpenManagerForAgent(id);
            };

            menu.ItemsSource = new Control[]
            {
                refresh,
                availability,
                new Separator(),
                settings
            };

            menu.Opening += (_, _) =>
            {
                refresh.IsEnabled = CanReloadPage(id);
                availability.IsEnabled = CanChangeSleep(id);
            };

            return menu;

            MenuItem DurationMenu(string heading, string unit, int maximum, TimeSpan step)
            {
                var choices = new List<MenuItem>();
                for (var count = 1; count <= maximum; count++)
                {
                    var duration = TimeSpan.FromTicks(step.Ticks * count);

                    var suffix = count == 1
                        ? unit
                        : unit + "s";

                    var choice = new MenuItem { Header = "+" + count + " " + suffix };
                    choice.Click += (_, _) => BeginSleepChange(id, DateTimeOffset.UtcNow.Add(duration));
                    choices.Add(choice);
                }

                return new MenuItem { Header = heading, ItemsSource = choices };
            }
        }

        private void ReloadPage(string id)
        {
            if (!CanReloadPage(id))
                return;

            var agent = _catalog.Agents.FirstOrDefault(item => item.Id == id && !item.Disabled);
            if (agent != null && _browsers.TryGetValue(id, out var browser))
                browser.ReloadAgentPage(new Uri(agent.Url));
        }

        private void RefreshRecovery()
        {
            var browser = ActiveBrowser;
            _recovery.Present(SelectedProvider, browser?.IsVisible == true
                ? browser.AgentConnectionError
                : null, !_handoffBusy);
        }

        private bool CanReloadPage(string id)
            => _closed == false && _handoffBusy == false && _selectedId == id && _pages.IsVisible
                && _browsers.TryGetValue(id, out var browser) && browser.IsVisible && ReferenceEquals(browser.Parent, _pages);


        private void BeginSleepChange(string id, DateTimeOffset? until)
        {
            if (CanChangeSleep(id))
                _saveTask = SaveSleepAsync(id, until);
        }

        private async Task SaveSleepAsync(string id, DateTimeOffset? until)
        {
            try
            {
                await Task.Run(() => _agentSettings.SaveAgentAvailability(id, until));
                if (_closed)
                    return;
                if (until == null)
                    _wakeTimes.Remove(id);
                else
                    _wakeTimes[id] = until.Value;
                UpdateAgentStatus();
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                FailedEvt?.Invoke("Could not save agent availability: " + error.Message);
            }
        }

        private void UpdateAgentStatus()
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var item in _indicators)
            {
                var busy = _browsers.TryGetValue(item.Key, out var browser) && _awaiting.Contains(browser);
                var sleeping = _wakeTimes.TryGetValue(item.Key, out var until) && until > now;
                item.Value.SetActive(busy);
                if (_sleepIndicators.TryGetValue(item.Key, out var indicator))
                    indicator.SetActive(sleeping && busy == false && _occluded == false && _manager == null);
                if (_buttons.TryGetValue(item.Key, out var button))
                {
                    if (button.ContextMenu?.Items.OfType<MenuItem>().FirstOrDefault() is { } reload)
                        reload.IsEnabled = CanReloadPage(item.Key);
                    var agent = _catalog.Agents.First(agent => agent.Id == item.Key);
                    if (ToolTip.GetTip(button) is ToolTip { Content: AgentToolTipView profile })
                    {
                        var count = AllEntries().Count(entry => entry.Key == item.Key && _awaiting.Contains(entry.Value));
                        profile.Update(agent, _wakeTimes.TryGetValue(item.Key, out var wakeAt)
                            ? wakeAt
                            : null, count, now);
                    }
                }
            }
            _manager?.SetSleepingAgents(_wakeTimes.Where(entry => entry.Value > now).Select(entry => entry.Key).ToArray(), _occluded == false);
            if (CanUseGame && _closed == false && TopLevel.GetTopLevel(this) != null && _wakeTimes.Values.Any(time => time > now))
            {
                var remaining = _wakeTimes.Values.Where(time => time > now).Min() - now;
                _wakeTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(remaining.TotalMilliseconds, 1, 10000));
                _wakeTimer.Start();
            }
            else
                _wakeTimer.Stop();
        }

        private void Select(string id, bool binding = false)
        {
            if ((_handoffBusy && binding == false) || _closed)
                return;

            var agent = _catalog.Agents.FirstOrDefault(item => item.Id == id && item.Disabled == false);
            var previous = _selectedId;

            _selectedId = agent?.Id
                ?? "";

            if (agent != null && (_projectScoped == false || _project?.Name.Length > 0) && _browsers.ContainsKey(id) == false)
            {
                var browser = new BrowserView("AI");
                var owner = _project;

                browser.AgentPageChangedEvt += page =>
                {
                    var current = _catalog.Agents.FirstOrDefault(item => item.Id == id && item.Disabled == false);
                    if (current != null)
                        owner?.RememberAgentPage(id, current.Url, page);
                };

                if (owner != null)
                {
                    browser.ResourceCapturedEvt += capture => ResourceCapturedEvt?.Invoke(owner, capture, agent, browser);
                    ConfigureCapture(browser, owner, agent);
                }
                browser.SetApplicationFullscreen(_applicationFullscreen);
                browser.ApplicationEscapeRequestedEvt += () => ApplicationEscapeRequestedEvt?.Invoke();
                browser.ConfigureAiOrigins(new Uri(agent.Url), new Uri(agent.Url));
                browser.FullscreenChangedEvt += _ => FullscreenRequestedEvt?.Invoke(false);
                browser.DiagnosticErrorEvt += error => DiagnosticErrorEvt?.Invoke(error);
                browser.AgentConnectionChangedEvt += RefreshRecovery;
                browser.FailedEvt += message => FailedEvt?.Invoke(agent.Name + ": " + message);
                _browsers.Add(id, browser);
                _pages.Children.Add(browser);

                var address = owner?.AgentPage(id, agent.Url)
                    ?? new Uri(agent.Url);

                browser.Navigate(address);
            }

            UpdateVisibility();
            if (binding == false)
            {
                if (_selectedId.Length != 0 && _selectedId != previous)
                {
                    _fallbackAgentId = _selectedId;
                    _selectionSaveTask = RememberSelectionAsync(_selectionSaveTask, _selectedId);
                }
                SelectionChangedEvt?.Invoke();
            }
        }

        public void SetWorkspaceReady(bool ready)
        {
            if (_workspaceReady == ready)
                return;

            _workspaceReady = ready;
            if (ready)
                RenderButtons();
            else if (_projectScoped)
                ClearButtons();
            UpdatePromptHeightLimit();
            UpdateAgentButtons();
            UpdateAgentStatus();
        }

        private void UpdateAgentButtons()
        {
            foreach (var button in _buttons)
            {
                button.Value.IsEnabled = CanUseGame && _handoffBusy == false;
                button.Value.Focusable = CanUseGame;
                if (CanUseGame)
                    button.Value.ContextMenu ??= SleepMenu(button.Key);
                else
                {
                    button.Value.ContextMenu?.Close();
                    button.Value.ContextMenu = null;
                }

                var background = CanUseGame && button.Key == _selectedId
                    ? "#183E60"
                    : "#121E2E";

                var border = CanUseGame && button.Key == _selectedId
                    ? "#4A96CB"
                    : "#2A3B51";

                button.Value.Background = StudioTheme.Brush(background);
                button.Value.BorderBrush = StudioTheme.Brush(border);
            }

            _browserFullscreen.IsEnabled = CanUseGame && _handoffBusy == false && ActiveBrowser != null;
            _agentStrip.Select(CanUseGame
                ? _buttons.GetValueOrDefault(_selectedId)
                : null);
        }

        private async Task RememberSelectionAsync(Task previous, string id)
        {
            await previous;

            try
            {
                await Task.Run(() => _agentSettings.SaveLastAgent(id));
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                FailedEvt?.Invoke("Could not remember the selected agent: " + error.Message);
            }
        }

        private void UpdateVisibility()
        {
            HideTransientOverlays();
            UpdatePromptHeightLimit();
            UpdateAgentButtons();
            var active = ActiveBrowser;
            if (active != null)
            {
                active.IsVisible = _occluded == false && _manager == null;
                active.SetAgentPageActive(active.IsVisible);
            }
            foreach (var page in AllEntries())
                if (ReferenceEquals(page.Value, active) == false)
                {
                    page.Value.IsVisible = false;
                    page.Value.SetAgentPageActive(false);
                }
            _emptyPage.IsVisible = active == null;
            RefreshRecovery();
            UpdateAgentStatus();
        }

        private void OpenManager()
            => OpenManagerForAgent(null);

        private void OpenManagerForAgent(string? agentId)
        {
            if (_closed || (agentId != null && _catalog.Agents.All(agent => agent.Id != agentId)))
                return;
            if (_manager != null)
            {
                if (agentId != null)
                    _manager.SelectAgent(agentId);

                return;
            }
            if (_handoffBusy)
            {
                _managerAfterHandoff = true;
                _managerAgentAfterHandoff = agentId;
                ToolTip.SetTip(_settings, "Settings will open when the current attachment transfer finishes.");

                return;
            }

            if (TopLevel.GetTopLevel(this) is not Window owner)
                return;

            _managerAfterHandoff = false;
            _managerAgentAfterHandoff = null;
            ToolTip.SetTip(_settings, "Manage agents, order and tags");
            var manager = new AgentManagerView(_catalog, _loadError);
            _manager = manager;
            UploadPreviewRequestedEvt?.Invoke();
            if (agentId != null)
                manager.SelectAgent(agentId);
            manager.CloseRequestedEvt += CloseManager;
            manager.SaveRequestedEvt += BeginSaveCatalog;
            manager.RemoveRequestedEvt += BeginRemoveAgent;
            var dialog = manager.CreateDialog();
            _managerDialog = dialog;
            UpdateVisibility();
            _ = ShowManagerAsync(owner, dialog, manager);
        }

        private async Task ShowManagerAsync(Window owner, GameDialogView dialog, AgentManagerView manager)
        {
            try
            {
                await dialog.ShowOwnedAsync(owner);
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                FailedEvt?.Invoke("Could not open agent settings: " + error.Message);
            }
            finally
            {
                if (ReferenceEquals(_manager, manager))
                    CloseManager();
            }
        }

        private void CloseManager()
        {
            var manager = _manager;
            var dialog = _managerDialog;
            _manager = null;
            UploadPreviewRequestedEvt?.Invoke();
            _managerDialog = null;
            dialog?.Complete();
            manager?.Dispose();
            UpdateVisibility();
        }

        private bool CanReuseBrowserConfiguration(AgentCatalogDto catalog)
        {
            if (catalog.Agents.Count != _catalog.Agents.Count || catalog.Tags.SequenceEqual(_catalog.Tags) == false)
                return false;

            return catalog.Agents.All(agent => _catalog.Agents.Any(old =>
                old.Id == agent.Id && old.Name == agent.Name && old.Url == agent.Url
                && old.IconSource == agent.IconSource
                && old.Disabled == agent.Disabled && old.Tags.Count == agent.Tags.Count
                && old.Tags.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(agent.Tags)));
        }

        private void BeginRemoveAgent(AgentDefinitionDto agent)
        {
            if (_closed || _manager == null || _saveTask.IsCompleted == false)
                return;

            _saveTask = RemoveAgentAsync(agent);
        }

        private async Task RemoveAgentAsync(AgentDefinitionDto agent)
        {
            var manager = _manager;
            if (manager == null || TopLevel.GetTopLevel(manager) is not Window owner)
                return;
            if (_handoffBusy || (CancelAgentActivitiesRequestedEvt == null
                && (_configurationBusy || AllEntries().Any(entry => entry.Key == agent.Id && _awaiting.Contains(entry.Value)))))
            {
                manager.ShowError("Finish or cancel active activities and attachment transfers before removing an agent.");

                return;
            }

            manager.SetSaving(true);
            var committed = false;

            try
            {
                var dialog = new AgentRemoveDialog(agent.Name);
                if (await dialog.ShowOwnedAsync(owner) == false)
                    return;
                if (_closed || ReferenceEquals(_manager, manager) == false)
                    return;
                if (await PrepareAgentChangesAsync(new[] { agent.Id }) == false)
                    return;
                if (_closed || ReferenceEquals(_manager, manager) == false)
                    return;

                var catalog = new AgentCatalogDto(_catalog.Agents.Where(item => item.Id != agent.Id), _catalog.Tags);
                await Task.Run(() => _store.Save(catalog));
                committed = true;
                if (_closed)
                    return;

                _catalog = catalog;
                _loadError = null;
                manager.ShowError("");
                foreach (var entry in AllEntries().Where(entry => entry.Key == agent.Id).ToArray())
                {
                    entry.Value.CloseBrowser();
                    _pages.Children.Remove(entry.Value);
                }
                foreach (var project in _projectSessions)
                    project.AgentBrowsers.Remove(agent.Id);
                _browsers.Remove(agent.Id);
                _wakeTimes.Remove(agent.Id);
                RenderButtons();

                var selected = _catalog.Agents.FirstOrDefault(item => item.Id == _selectedId && item.Disabled == false)
                    ?? _catalog.Agents.FirstOrDefault(item => item.Disabled == false);

                Select(selected?.Id
                    ?? "");
                manager.RemoveAgent(agent.Id);
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);

                var message = committed
                    ? "The agent was removed from agents.xml, but the view could not be refreshed: "
                    : "Could not remove the agent: ";

                manager.ShowError(message + error.Message);
            }
            finally
            {
                manager.SetSaving(false);
            }
        }

        private void BeginSaveCatalog(AgentCatalogDto catalog)
        {
            if (_manager == null || _closed)
                return;

            if (_saveTask.IsCompleted == false)
            {
                _manager.ShowError("Agent settings are already being saved. Wait for that save to finish.");

                return;
            }
            if (_handoffBusy)
            {
                _manager.ShowError("Finish the current attachment transfer before saving agent settings.");

                return;
            }

            _saveTask = SaveCatalogAsync(catalog);
        }

        private async Task SaveCatalogAsync(AgentCatalogDto catalog)
        {
            var manager = _manager;
            if (manager == null || _closed)
                return;

            var reuseBrowsers = CanReuseBrowserConfiguration(catalog);
            manager.SetSaving(true);
            var committed = false;

            try
            {
                AgentCatalogStore.Validate(catalog);
                manager.ShowError("");
                var previous = _catalog;

                var disrupted = previous.Agents.Where(old => catalog.Agents.All(agent => agent.Id != old.Id)
                    || catalog.Agents.Any(agent => agent.Id == old.Id
                        && (agent.Url != old.Url || (agent.Disabled && old.Disabled == false))))
                    .Select(agent => agent.Id).ToArray();

                if (await PrepareAgentChangesAsync(disrupted) == false)
                    return;

                if (_closed || ReferenceEquals(_manager, manager) == false)
                    return;

                await Task.Run(() => _store.Save(catalog));
                committed = true;

                if (_closed)
                    return;

                _catalog = catalog;
                _loadError = null;
                if (reuseBrowsers)
                {
                    _buttonPanel.Children.Clear();
                    foreach (var agent in catalog.Agents)
                    {
                        if (_buttons.TryGetValue(agent.Id, out var button) && button.Content is StackPanel label)
                        {
                            label.Children.OfType<AgentResourceMarkerView>().Single().IsVisible = agent.PreferForResources;
                            _buttonPanel.Children.Add(button);
                        }
                    }
                    UpdateAgentStatus();
                }
                else
                {
                    foreach (var pair in AllEntries())
                    {
                        var agent = catalog.Agents.FirstOrDefault(item => item.Id == pair.Key);
                        var old = previous.Agents.FirstOrDefault(item => item.Id == pair.Key);
                        if (agent != null && old?.Url != agent.Url)
                        {
                            pair.Value.ConfigureAiOrigins(new Uri(agent.Url), new Uri(agent.Url));
                            pair.Value.Navigate(new Uri(agent.Url));
                        }
                    }

                    RenderButtons();
                }

                var selected = catalog.Agents.FirstOrDefault(agent => agent.Id == _selectedId && agent.Disabled == false)
                    ?? catalog.Agents.FirstOrDefault(agent => agent.Disabled == false);

                CloseManager();

                var id = selected?.Id
                    ?? "";

                if (reuseBrowsers == false)
                    Select(id);
                else if (previous.Agents.Any(agent => agent.Id == id && agent.PreferForResources != SelectedAgentPrefersResources))
                    ResourcePreferenceChangedEvt?.Invoke();
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                manager.ShowError((committed
                    ? "agents.xml was saved, but the view could not be refreshed: "
                    : "Could not save agents.xml: ") + error.Message);
            }
            finally
            {
                manager.SetSaving(false);
            }
        }

        private async Task<bool> PrepareAgentChangesAsync(IReadOnlyList<string> ids)
        {
            if (_closed || _handoffBusy)
                return false;
            if (ids.Count == 0)
                return true;

            if (AllEntries().Any(entry => ids.Contains(entry.Key) && entry.Value.HasPendingPost))
            {
                _manager?.ShowError("An earlier posting command for this agent is still pending. Wait for it to finish before changing its connection, disabling it or removing it.");

                return false;
            }

            if (CancelAgentActivitiesRequestedEvt is { } cancel)
            {
                if (await cancel(Array.AsReadOnly(ids.ToArray())) == false)
                    return false;
            }
            else if (_configurationBusy || AllEntries().Any(entry => ids.Contains(entry.Key) && _awaiting.Contains(entry.Value)))
            {
                _manager?.ShowError("Agents are working or settings are being saved. Reordering, descriptions, notes and ratings can be saved; connection or visibility changes must wait until those tasks finish or are cancelled.");

                return false;
            }

            return _closed == false && _handoffBusy == false;
        }
    }
}
