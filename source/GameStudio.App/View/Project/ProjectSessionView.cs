using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Presents the selected game's session within the Studio workspace.</summary>
    internal sealed class ProjectSessionView
    {
        private TaskCompletionSource<bool>? _storageCompletion;
        private long _agentSaveVersion;
        private long _screenshotSaveVersion;
        private long _resourceModeSaveVersion;
        private readonly Dictionary<string, AgentPageDto> _agentPages = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _pageSaveVersions = new(StringComparer.Ordinal);

        public string Id { get; } = Guid.NewGuid().ToString("N");
        public ProjectFilesProxy Files { get; }
        public BrowserView Browser { get; }
        public Border GameFrame { get; }
        public TextBox Prompt { get; }
        public PromptHistoryView History { get; }
        public PromptLibraryModel Prompts { get; }
        public PromptWorkspaceView Workspace { get; }
        public Grid Layout { get; }
        public ActivitiesView ActivityPane { get; } = new(ActivityPresentationEnum.Board);
        public HistoryView HistoryPane { get; } = new();
        public ResourcePageView ResourcePane { get; } = new();
        public ProjectPanelsView Panels { get; }
        private bool _historyBusy;

        public bool HistoryBusy
        {
            get
                => _historyBusy || Files.DeletingCheckpoint;
            set
                => _historyBusy = value;
        }

        public bool UpdateFileBusy(bool handoffBusy, bool changesAtRisk)
        {
            var busy = handoffBusy || StorageBusy || _historyBusy || changesAtRisk;
            Files.SetBusy(busy, changesAtRisk);

            return busy || Files.DeletingCheckpoint;
        }

        public Task HistoryCompletion { get; set; } = Task.CompletedTask;
        private NativeProjectEngine? _boundEngine;
        private Action<ProjectHistoryUpdateDto>? _historyHandler;
        private Action<string>? _engineFailureHandler;
        public StudioSplitterView Divider { get; }
        public DiffActivityModel Activities { get; } = new();
        public SourceInventoryCache Inventory { get; } = new();
        public SemaphoreSlim ApplicationGate { get; } = new(1, 1);
        public bool StorageBusy { get; private set; }
        public Task StorageCompletion
            => _storageCompletion?.Task
                ?? Task.CompletedTask;

        public bool Unread { get; set; }
        public string? UnreadFaultId { get; set; }
        public bool Closing { get; set; }
        public List<Task> ImportTasks { get; } = new();
        public Dictionary<string, ProjectRequestModel> Requests { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Task> ListenerCleanup { get; } = new(StringComparer.Ordinal);
        public string Name { get; private set; }
        public string? LastAgentId { get; set; }
        public bool IncludeScreenshot { get; set; } = true;
        public bool ResourceMode { get; set; } = true;
        public Dictionary<ResourceCaptureSession, Task> ResourceCaptures { get; } = new();
        public ResourceBundleDto? StartingPoint { get; set; }
        public Dictionary<string, BrowserView> AgentBrowsers { get; } = new(StringComparer.Ordinal);
        public Task SettingsCompletion { get; private set; } = Task.CompletedTask;
        public event Action<string>? SettingsFailedEvt;
        public event Action<Exception>? DiagnosticErrorEvt;

        public void RestoreAgentPages(StudioMetadataDto metadata)
        {
            ArgumentNullException.ThrowIfNull(metadata);

            foreach (var page in metadata.AgentPages.Values)
                _agentPages[page.AgentId] = page;
        }

        public Uri AgentPage(string id, string websiteUrl)
        {
            var website = new Uri(websiteUrl);
            if (_agentPages.TryGetValue(id, out var saved) && saved.WebsiteUrl == website.AbsoluteUri)
                return new Uri(saved.PageUrl);

            return website;
        }

        public void RememberAgentPage(string id, string websiteUrl, string pageUrl)
        {
            if (Closing || Name.Length == 0)
                return;

            var page = new AgentPageDto(id, websiteUrl, pageUrl);
            if (_agentPages.TryGetValue(id, out var previous) && previous.WebsiteUrl == page.WebsiteUrl && previous.PageUrl == page.PageUrl)
                return;

            _agentPages[id] = page;
            var version = _pageSaveVersions.GetValueOrDefault(id) + 1;
            _pageSaveVersions[id] = version;
            SettingsCompletion = SaveAgentPageAsync(SettingsCompletion, page, version);
        }

        private async Task SaveAgentPageAsync(Task previous, AgentPageDto page, long version)
        {
            await previous;
            if (_pageSaveVersions[page.AgentId] != version)
                return;

            try
            {
                await Task.Run(() => Files.SaveAgentPage(page));
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                SettingsFailedEvt?.Invoke("Could not remember this game's agent page: " + error.Message);
            }
        }

        public void RememberAgent(string id)
        {
            if (Name.Length == 0 || LastAgentId == id || id.Length == 0)
                return;

            LastAgentId = id;
            var version = ++_agentSaveVersion;
            SettingsCompletion = SaveAgentAsync(SettingsCompletion, id, version);
        }

        private async Task SaveAgentAsync(Task previous, string id, long version)
        {
            await previous;
            if (version != _agentSaveVersion)
                return;

            try
            {
                await Task.Run(() => Files.SaveLastAgent(id));
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                SettingsFailedEvt?.Invoke("Could not remember this game's agent: " + error.Message);
            }
        }

        public void RememberResourceMode(bool enabled)
        {
            if (Closing || ResourceMode == enabled)
                return;

            ResourceMode = enabled;
            if (Name.Length == 0)
                return;

            var version = ++_resourceModeSaveVersion;
            SettingsCompletion = SaveResourceModeAsync(SettingsCompletion, enabled, version);
        }

        private async Task SaveResourceModeAsync(Task previous, bool enabled, long version)
        {
            await previous;
            if (version != _resourceModeSaveVersion)
                return;

            try
            {
                await Task.Run(() => Files.SaveResourceMode(enabled));
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                SettingsFailedEvt?.Invoke("Could not remember this game's Resource mode preference: " + error.Message);
            }
        }

        public void RememberScreenshot(bool includeScreenshot)
        {
            if (Closing || IncludeScreenshot == includeScreenshot)
                return;

            IncludeScreenshot = includeScreenshot;
            if (Name.Length == 0)
                return;

            var version = ++_screenshotSaveVersion;
            SettingsCompletion = SaveScreenshotAsync(SettingsCompletion, includeScreenshot, version);
        }

        private async Task SaveScreenshotAsync(Task previous, bool includeScreenshot, long version)
        {
            await previous;
            if (version != _screenshotSaveVersion)
                return;

            try
            {
                await Task.Run(() => Files.SaveIncludeScreenshot(includeScreenshot));
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                SettingsFailedEvt?.Invoke("Could not remember this game's snap preference: " + error.Message);
            }
        }

        public void SetStorageBusy(bool busy)
        {
            if (StorageBusy == busy)
                return;

            StorageBusy = busy;
            if (busy)
                _storageCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            else
                _storageCompletion?.TrySetResult(true);
        }

        public void SetGameFrameFullscreen(bool fullscreen)
        {
            GameFrame.BorderThickness = fullscreen
                ? new Thickness(0)
                : new Thickness(1, 0, 1, 1);

            GameFrame.Margin = fullscreen
                ? new Thickness(0)
                : new Thickness(0, 0, 10, 0);

            GameFrame.Padding = new Thickness(0);
            Browser.SetBottomCornerRadius(fullscreen
                ? 0
                : StudioTabHeaderView.CornerSize - 1);

            GameFrame.CornerRadius = fullscreen
                ? new CornerRadius(0)
                : new CornerRadius(0, 0, StudioTabHeaderView.CornerSize, StudioTabHeaderView.CornerSize);
        }

        public void RefreshName()
        {
            if (Files.State.HasProject)
            {
                Name = Files.State.Name;
                ResourcePane.SetProjectName(Name);
                Prompts.SetGamePath(Files.State.GamePath);
                ActivityPane.Present(Id, Name, Activities.Snapshot());
                BindEngine();
            }
        }

        public ProjectSessionView(ProjectFilesProxy files) : this(files, new PromptLibraryModel())
        {
        }

        public ProjectSessionView(ProjectFilesProxy files, PromptLibraryModel prompts)
        {
            Files = files
                ?? throw new ArgumentNullException(nameof(files));

            Prompts = prompts
                ?? throw new ArgumentNullException(nameof(prompts));

            if (files.State.HasProject)
                Prompts.SetGamePath(files.State.GamePath);

            Name = files.State.HasProject
                ? files.State.Name
                : "";

            Browser = files.State.HasProject
                ? new BrowserView(GamePreviewProcess.Profile(Id), true)
                : new BrowserView("Studio");

            Prompt = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Watermark = "Describe the change you want the AI to make…",
                VerticalContentAlignment = VerticalAlignment.Top
            };

            History = new PromptHistoryView(Prompt, Prompts);
            Workspace = new PromptWorkspaceView(Prompt, History);
            Divider = new StudioSplitterView(GridResizeDirection.Rows) { IsVisible = false };
            Layout = new Grid { RowDefinitions = ComposerLayoutStyle.CreateRows(false) };
            Layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            GameFrame = new Border
            {
                Child = Browser, BorderBrush = StudioTheme.Brush("#4AA5CE"),
                BorderThickness = new Thickness(1, 0, 1, 1), CornerRadius = new CornerRadius(0, 0, StudioTabHeaderView.CornerSize, StudioTabHeaderView.CornerSize),
                Margin = new Thickness(0, 0, 10, 0), Padding = new Thickness(0), ClipToBounds = true
            };

            Browser.SetBottomCornerRadius(StudioTabHeaderView.CornerSize - 1);
            Layout.Children.Add(GameFrame);
            Grid.SetRow(Divider, 1);
            Layout.Children.Add(Divider);
            Panels = new ProjectPanelsView(ActivityPane, HistoryPane, ResourcePane) { IsVisible = false };
            Activities.ResultAvailableEvt += Panels.ResultAvailable;
            Activities.FaultAvailableEvt += Panels.FaultAvailable;
            Grid.SetRow(Panels, 2);
            Layout.Children.Add(Panels);

            Activities.ChangedEvt += (rows, reveal) =>
            {
                Panels.SetActivityCount(Activities.ActiveCount);
                ActivityPane.Present(Id, Name, rows);
                Panels.SynchronizeAttention(rows);
                Files.Engine?.SynchronizeActivities(rows);
                RefreshHistoryAdmission();
                if (reveal)
                    Panels.ActivityUpdated();
            };

            ActivityPane.Present(Id, Name, Activities.Snapshot());
            Panels.SetActivityCount(Activities.ActiveCount);
            BindEngine();
        }

        public void RefreshHistoryAdmission()
        {
            var unavailable = Files.NativeEngineEnabled && (Files.Engine == null || Files.Engine.IsClosing);
            HistoryPane.SetAdmission(Activities.PatchActiveCount > 0, HistoryBusy || unavailable);
            HistoryPane.SetCheckpointAvailable(Files.State.HasProject && Files.Engine != null);
        }

        private bool _readingSaves;
        private bool _refreshSaves;
        public UserSaveSummaryDto? Saves { get; private set; }
        public event Action? SavesUpdatedEvt;

        private void ScheduleSaveRefresh()
            => Avalonia.Threading.Dispatcher.UIThread.Post(RefreshSaves);

        public void RefreshSaves()
        {
            if (SavesUpdatedEvt == null)
            {
                Saves = null;

                return;
            }

            _refreshSaves = true;
            if (_readingSaves == false)
                _ = ReadSavesAsync();
        }

        private async Task ReadSavesAsync()
        {
            _readingSaves = true;

            try
            {
                while (_refreshSaves && Closing == false)
                {
                    _refreshSaves = false;
                    var engine = Files.Engine;
                    UserSaveSummaryDto? summary = null;
                    if (engine != null)
                    {
                        try { summary = await UserSaveSummaryDto.ReadAsync(engine.Storage); }
                        catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); }
                    }
                    if (Closing || ReferenceEquals(engine, Files.Engine) == false)
                        continue;

                    Saves = summary;
                    SavesUpdatedEvt?.Invoke();
                    await Task.Delay(500);
                }
            }
            finally { _readingSaves = false; }
        }

        public void BindEngine()
        {
            if (ReferenceEquals(_boundEngine, Files.Engine))
            {
                RefreshHistoryAdmission();

                return;
            }
            if (_boundEngine != null)
            {
                _boundEngine.UserSavesChangedEvt -= ScheduleSaveRefresh;
                if (_historyHandler != null)
                    _boundEngine.HistoryChangedEvt -= _historyHandler;
                if (_engineFailureHandler != null)
                    _boundEngine.FollowUpFailedEvt -= _engineFailureHandler;
            }
            var engine = Files.Engine;
            _boundEngine = engine;
            if (engine != null)
                engine.UserSavesChangedEvt += ScheduleSaveRefresh;
            RefreshSaves();
            if (engine == null)
            {
                RefreshHistoryAdmission();

                return;
            }
            RefreshHistoryAdmission();

            _historyHandler = update => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (Closing || ReferenceEquals(engine, Files.Engine) == false)
                    return;
                HistoryPane.Present(update);
                Workspace.SetCreation(engine.IsCreating, engine.Creation?.StartingPointResourceId != null, StartingPoint);
                if (update.Reveal)
                    Panels.HistoryUpdated(update.RecentName);
            });

            engine.HistoryChangedEvt += _historyHandler;

            _engineFailureHandler = message => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (Closing == false && ReferenceEquals(engine, Files.Engine))
                    SettingsFailedEvt?.Invoke(message);
            });

            engine.FollowUpFailedEvt += _engineFailureHandler;
            HistoryPane.ResetArrivals();
            if (engine.HasHistorySnapshot)
                HistoryPane.Present(engine.CurrentHistory);
            Workspace.SetCreation(engine.IsCreating, engine.Creation?.StartingPointResourceId != null, StartingPoint);

        }
    }
}
