using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using GameStudio.Core.Response;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;
using SkiaSharp;

namespace GameStudio.App
{
    /// <summary>Hosts a WebView2 surface and routes browser events and requests for its assigned role.</summary>
    internal sealed class BrowserView : NativeControlHost, IDiffResponseSource, IDiffCandidateValidator, IDiffResponseCandidates, IDiffReadDiagnostics, IDiffDownloadSource, IDiffReadContextSource, IProviderResponsePage
    {
        private static bool WebViewsDisabled
            => DevelopmentSwitches.DisableWebViewsForTesting;

        private readonly string _profilePath;
        private ResourceLibraryStore? _captureLibrary;
        private string _captureProject = "";
        private string _captureAgent = "";
        private BrowserResourceCapture? _resourceCapture;
        private bool _resourceMode = true;
        public event Action<ResourceCaptureSession>? ResourceCapturedEvt;

        public void ConfigureResourceCapture(ResourceLibraryStore library, string project, string agent, bool enabled)
        {
            ArgumentNullException.ThrowIfNull(library);
            ArgumentNullException.ThrowIfNull(project);
            ArgumentNullException.ThrowIfNull(agent);
            _captureLibrary = library;
            _captureProject = project;
            _captureAgent = agent;
            _resourceMode = enabled;
            AttachResourceCapture();
        }

        public void StopResourceCapture()
        {
            _resourceCapture?.Dispose();
            _resourceCapture = null;
        }

        public void SetResourceMode(bool enabled)
        {
            _resourceMode = enabled;
            if (_resourceCapture != null)
                _resourceCapture.Enabled = enabled;
        }

        private void AttachResourceCapture()
        {
            _resourceCapture?.Dispose();
            _resourceCapture = null;
            if (_captureLibrary == null || _controller == null || _projectFiles != null || _resourcePreview != null)
                return;
            _resourceCapture = new BrowserResourceCapture(_controller.CoreWebView2, _captureLibrary, _captureProject, _captureAgent) { Enabled = _resourceMode };
            _resourceCapture.CapturedEvt += capture => ResourceCapturedEvt?.Invoke(capture);
        }

        private readonly bool _isolatedGame;
        private bool _initializationStarted;
        private Task _initializationTask = Task.CompletedTask;
        private GamePreviewProcess? _previewProcess;
        private GamePreviewMonitor? _previewMonitor;
        private bool _previewStopped;
        private bool _previewStopping;
        private bool _previewUnresponsive;
        private readonly Stopwatch _agentStall = new();

        public bool RecentlyReportedAgentStall
            => _agentStall.IsRunning && _agentStall.Elapsed < TimeSpan.FromSeconds(8)
                && _controller != null && !_agentInactive && base.IsEffectivelyVisible;

        private void RecordAgentStall()
        {
            // Context for an existing preview warning only. Never alert on an agent event alone.
            if (_aiOrigins.Count > 0 && !_agentInactive && base.IsEffectivelyVisible)
                _agentStall.Restart();
        }
        private Task _previewStop = Task.CompletedTask;
        private Task<byte[]>? _pendingCapture;
        public DiffReadStatusDto? LastDiffRead
            => _responses.LastDiffRead;
        private TaskCompletionSource<bool> _initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task WhenInitialized
            => _initialized.Task;
        /// <summary>The hosted game has acknowledged startup, beyond browser controller creation.</summary>
        public bool GameReady
            => _gameStartupPhase == "ready";

        public bool CanCaptureGameScreenshot
            => _controller != null && _controllerFailed == false && _previewUnresponsive == false
                && _previewStopping == false && _previewStopped == false && _gameStartupPhase is "ready" or "failed";

        public bool PreviewStopped
            => _previewStopped || _controllerFailed || _gameStartupPhase == "failed";

        public bool PreviewStopping
            => _previewStopping;

        public GamePreviewRecoveryEnum PreviewRecovery
            => _previewStopping
                ? GamePreviewRecoveryEnum.Stopping
                : _previewStopped
                    ? GamePreviewRecoveryEnum.Stopped
                    : _controllerFailed || _gameStartupPhase == "failed"
                        ? GamePreviewRecoveryEnum.Failed
                        : _previewUnresponsive
                            ? GamePreviewRecoveryEnum.Unresponsive
                            : GamePreviewRecoveryEnum.None;

        public string PreviewStatus
            => _previewStopping
                ? "Finishing accepted saves before stopping the preview…"
                : _previewStopped
                    ? "Preview stopped. Your project and agent pages remain available."
                    : _previewUnresponsive
                        ? "Preview is not responding. Stop it to keep working on the project."
                        : PreviewStopped
                            ? "Preview could not run. You can still send the project to an agent."
                            : "Stop the game preview; keep the project open for editing.";

        public Task ProjectActivation { get; private set; } = Task.CompletedTask;
        public Task ProjectRefresh { get; private set; } = Task.CompletedTask;

        public string InitializationReport { get; private set; } = "not started";
        private readonly HashSet<string> _aiOrigins = new(StringComparer.OrdinalIgnoreCase);
        private readonly SubclassProcedure _procedure;
        private CoreWebView2Controller? _controller;
        private bool _controllerFailed;
        private bool _themeSubscribed;
        private string[]? _shellThemeStyles;
        private string? _appliedTheme;
        private int _themeRevision;
        private long _projectRefreshVersion;
        private IntPtr _window;
        private readonly NativeBottomCornerMask _cornerMask = new();
        private readonly NativeBottomCornerMask _holderCornerMask = new();
        private double _bottomCornerRadius;
        private double _rightOcclusion;
        private bool _cornerMaskFailed;
        private string? _pendingUrl;
        private string? _reportedAgentPage;
        private bool _agentRecoveryUsed;
        private readonly Stopwatch _agentConnected = new();
        private bool _agentPageReady;
        private int _generation;
        private int _responsePageVersion;
        private int _resourceDocumentVersion;
        private string _wrapperHostSessionId = Guid.NewGuid().ToString("N");
        private ProjectFilesProxy? _projectFiles;
        private Uri? _studioUri;
        private StudioContent? _studioContent;
        private SemaphoreSlim? _engineGate;
        private readonly StorageProtocolSession _engineStorage = new();
        private int _nativeEnginePending;
        private bool _engineClosing;
        private readonly ProviderResponseReader _responses;
        private readonly SemaphoreSlim _resourceAttachmentGate = new(1, 1);
        private double _gameVolume = 1;
        private bool _muted;
        private bool _presentation;
        private bool _applicationFullscreen;
        private bool? _projectBusy;
        private bool _projectChangesAtRisk;
        private bool _gameEditorMode;
        private long _gameModeVersion;
        private readonly BrowserScriptReader _responseReader = new();
        private DiffFrameReader? _frameReader;
        private readonly BrowserScriptReader _blobReader = new();
        private readonly DiffDownloadClient _diffDownloads = new();
        private Uri? _resourcePreview;
        private ResourcePreviewContent? _previewContent;
        private ResourcePreviewTransport? _previewTransport;
        private readonly UploadProgressView _uploadProgress = new();
        private bool _postingFiles;
        private bool _postingText;
        private bool _preparingFiles;
        private int _postingFeedbackPageVersion = -1;
        private readonly BrowserPostingTransport _postingTransport = new(TimeSpan.FromSeconds(20));
        private string? _projectSessionId;
        private bool _projectInactive;
        private bool _agentWorking;
        private bool _agentInactive;
        private int _awakeOperations;
        private bool _navigationComplete;
        private bool _gameStartupPending;
        private string _gameStartupPhase = "idle";
        private string? _applyFocusSession;
        private long _gameStartupVersion;
        private string _gameStartupSession = "";
        private readonly Stopwatch _gameStartupClock = new();
        private ulong? _loadingNavigation;
        private bool _suspensionDeferred;
        private Task _suspensionTail = Task.CompletedTask;

        private static readonly JsonSerializerOptions BridgeJson = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private static readonly JsonSerializerOptions StorageJson = new(BridgeJson) { MaxDepth = 128 };

        public event Action<string>? FailedEvt;
        public event Action? AgentConnectionChangedEvt;
        public string? AgentConnectionError { get; private set; }

        public bool HasPendingPost
            => _preparingFiles || _postingFiles || _postingText || _postingTransport.HasPendingCommand;
        public event Action<Exception>? DiagnosticErrorEvt;
        public event Action<string>? AgentPageChangedEvt;
        public event Action<bool>? PreviewLoadingChangedEvt;
        public event Action<string>? WarningEvt;
        public event Action<string>? SuspensionDeferredEvt;
        public event Action<string>? GameStartupChangedEvt;
        public event Action? PreviewStateChangedEvt;
        public event Action<bool>? PreviewResponsivenessChangedEvt;
        public event Action<bool>? FullscreenChangedEvt;
        public event Action? ApplicationEscapeRequestedEvt;
        public event Action? ProjectChangedEvt;
        public event Func<Task>? PrepareProjectRenameEvt;
        public event Func<bool, bool>? StorageBusyRequestedEvt;
        public event Func<bool, Task>? ApplicationBusyRequestedEvt;

        public void BindProjectSession(string sessionId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
            if (_projectSessionId != null && _projectSessionId != sessionId)
                throw new InvalidOperationException(
                    "A browser cannot be rebound to a different game session.");
            _projectSessionId = sessionId;
        }

        public void SetProjectActive(bool active)
        {
            ProjectActivation = ObserveProjectActivationAsync(active);
        }

        private async Task ObserveProjectActivationAsync(bool active)
        {
            try
            {
                await SetProjectActiveAsync(active);
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                WarningEvt?.Invoke(
                    "The game preview could not be activated. You can still repair the project with an agent.");
            }
        }

        public async Task SetProjectActiveAsync(bool active)
        {
            if (active == false)
                _uploadProgress.Hide();
            _projectInactive = active == false;
            if (_previewMonitor != null)
                _previewMonitor.Active = active;
            if (_projectInactive)
                _applyFocusSession = null;
            base.IsVisible = active;
            if (active)
                StartBrowser();

            await UpdateSuspensionAsync();
            if (active && _projectInactive == false)
            {
                await ApplyShellThemeAsync();

                var busy = _projectBusy;
                _projectBusy = null;
                if (busy.HasValue)
                    await SetProjectBusyAsync(busy.Value, _projectChangesAtRisk);
            }
        }

        public void SetRightOcclusion(double width)
        {
            if (double.IsFinite(width) == false || width < 0)
                throw new ArgumentOutOfRangeException(nameof(width));
            if (Math.Abs(_rightOcclusion - width) < 0.1)
                return;

            _rightOcclusion = width;
            ResizeBrowser();
        }

        public void SetBottomCornerRadius(double radius)
        {
            if (double.IsFinite(radius) == false || radius < 0)
                throw new ArgumentOutOfRangeException(nameof(radius));
            _bottomCornerRadius = radius;
            ResizeBrowser();
        }

        public void BringToFront()
        {
            if (_window != IntPtr.Zero)
                SetWindowPos(_window, IntPtr.Zero, 0, 0, 0, 0, 0x0013);
        }

        private Task UpdateSuspensionAsync()
        {
            var previous = _suspensionTail;
            return _suspensionTail = UpdateSuspensionCoreAsync(previous);
        }

        private async Task UpdateSuspensionCoreAsync(Task previous)
        {
            CoreWebView2Controller? controller = null;

            try
            {
                await previous;
                controller = _controller;
                if (controller == null)
                    return;

                controller.CoreWebView2.IsMuted = _muted || _projectInactive || _agentInactive;
                var core = controller.CoreWebView2;
                if ((_projectInactive || (_agentInactive && _agentWorking == false)) && _awakeOperations == 0 && _gameStartupPending == false)
                {
                    controller.IsVisible = false;
                    if (_navigationComplete == false || core.IsSuspended)
                        return;

                    var suspended = await core.TrySuspendAsync();
                    ReportSuspensionResult(controller, suspended);
                }
                else
                {
                    _suspensionDeferred = false;
                    core.Resume();
                    UpdateControllerVisibility();
                }
            }
            catch (Exception error)
            {
                if (controller != null && IsClosedController(error))
                {
                    RetireController(controller, error);

                    return;
                }

                DiagnosticErrorEvt?.Invoke(error);
                if (controller != null && ReferenceEquals(controller, _controller))
                    FailedEvt?.Invoke("Browser suspension: " + error.Message);
            }
        }

        private void ReportSuspensionResult(CoreWebView2Controller controller, bool suspended)
        {
            if (ReferenceEquals(controller, _controller) == false || (_projectInactive == false && (_agentInactive == false || _agentWorking))
                || _awakeOperations != 0 || _navigationComplete == false || _gameStartupPending)
                return;

            if (suspended)
            {
                _suspensionDeferred = false;

                return;
            }

            if (_suspensionDeferred)
                return;

            _suspensionDeferred = true;
            SuspensionDeferredEvt?.Invoke(
                "WebView2 deferred background suspension. The browser remains hidden and muted; suspension will be retried after navigation or an activity-state change.");
        }

        internal EngineBridgeTransport OpenEngineTransport(byte[] page)
        {
            if (_controller == null || _projectFiles != null || _resourcePreview != null || _aiOrigins.Count != 0 || _pendingUrl != null)
                throw new InvalidOperationException(
                    "A dedicated, initialized browser is required.");

            return new EngineBridgeTransport(_controller.CoreWebView2, page);
        }

        internal Task OpenStudioExplorerAsync(byte[] page, ExplorerCatalog catalog)
        {
            if (_controller == null || _projectFiles != null || _resourcePreview != null || _aiOrigins.Count != 0 || _pendingUrl != null)
                throw new InvalidOperationException("A dedicated, initialized browser is required.");

            return StudioExplorerView.NavigateAsync(_controller.CoreWebView2, page, catalog);
        }

        public BrowserView(string profileName) : this(profileName, false)
        {
        }

        public BrowserView(string profileName, bool isolatedGame)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(profileName);
            _isolatedGame = isolatedGame;
            _projectInactive = isolatedGame;
            _responses = new ProviderResponseReader(this);
            _responseReader.DiagnosticErrorEvt += error => DiagnosticErrorEvt?.Invoke(error);
            _blobReader.DiagnosticErrorEvt += error => DiagnosticErrorEvt?.Invoke(error);
            LogicalChildren.Add(_uploadProgress);



            base.DetachedFromVisualTree += (_, _) => _uploadProgress.Hide();

            base.PropertyChanged += (_, args) =>
            {
                if (args.Property == IsVisibleProperty)
                {
                    RefreshPostingProgress();
                }
            };

            _profilePath = Path.Combine(StudioRuntime.Folders.BrowserData, profileName);
            _procedure = ProcessMessage;
            if (WebViewsDisabled)
            {
                InitializationReport = "WebViews disabled for native performance testing";
                _initialized.TrySetResult(false);
            }
        }

        public void ConfigureAiOrigins(Uri address, Uri freshChat)
        {
            ArgumentNullException.ThrowIfNull(address);
            ArgumentNullException.ThrowIfNull(freshChat);
            if (_previewContent != null)
                throw new InvalidOperationException(
                    "A resource preview cannot become an agent browser.");
            if (address.IsAbsoluteUri == false || freshChat.IsAbsoluteUri == false
                || address.Scheme != "https" || freshChat.Scheme != "https" || address.UserInfo.Length != 0 || freshChat.UserInfo.Length != 0)
                throw new ArgumentException(
                    "Agent origins must use HTTPS without credentials.");

            _reportedAgentPage = null;
            _agentRecoveryUsed = false;
            _aiOrigins.Clear();
            _aiOrigins.Add(address.GetLeftPart(UriPartial.Authority));
            _aiOrigins.Add(freshChat.GetLeftPart(UriPartial.Authority));
        }

        public void SetAgentWorking(bool working)
        {
            if (working && (_projectFiles != null || _aiOrigins.Count == 0))
                throw new InvalidOperationException(
                    "Only a configured AI browser can remain awake for agent work.");

            if (_agentWorking == working)
                return;

            _agentWorking = working;
            UpdateControllerVisibility();
            _ = UpdateSuspensionAsync();
        }

        public void SetAgentPageActive(bool active)
        {
            if (_projectFiles != null)
                throw new InvalidOperationException(
                    "Agent presentation cannot change a game browser.");
            if (_agentInactive == (active == false))
                return;

            if (active == false)
                _uploadProgress.Hide();
            _agentStall.Reset();
            _agentInactive = active == false;
            RefreshPostingProgress();
            UpdateControllerVisibility();
            _ = UpdateSuspensionAsync();
        }

        private void UpdateControllerVisibility()
        {
            UpdateController(controller => controller.IsVisible = _gameStartupPending || _awakeOperations > 0
                || (_projectInactive == false && (base.IsVisible || _agentWorking) && (_agentInactive == false || _agentWorking)));
        }

        private void UpdateController(Action<CoreWebView2Controller> update)
        {
            var controller = _controller;
            if (controller == null)
                return;

            try
            {
                update(controller);
            }
            catch (Exception error) when (IsClosedController(error))
            {
                RetireController(controller, error);
            }
        }

        internal static bool IsClosedController(Exception error)
        {
            return error is ObjectDisposedException
                || error is COMException { HResult: unchecked((int)0x8007139F) or unchecked((int)0x80010108) }
                || error is InvalidOperationException { InnerException: COMException inner } && IsClosedController(inner);
        }

        private static void CleanupClosedController(Action cleanup)
        {
            try
            {
                cleanup();
            }
            catch (Exception error) when (IsClosedController(error))
            {
                // A failed native process may already have closed its event sources.
            }
        }

        private void ReleaseController(CoreWebView2Controller? controller)
        {
            var preview = _previewTransport;
            _previewTransport = null;
            if (preview != null)
                CleanupClosedController(preview.Dispose);

            var frames = _frameReader;
            _frameReader = null;
            if (frames != null)
                CleanupClosedController(frames.Dispose);

            if (controller != null)
            {
                CleanupClosedController(() => controller.CoreWebView2.WebMessageReceived -= OnProjectMessage);
                CleanupClosedController(controller.Close);
            }
        }

        private void RetireController(CoreWebView2Controller controller, Exception error)
        {
            if (ReferenceEquals(controller, _controller) == false)
                return;

            _controller = null;
            _previewMonitor?.Dispose();
            _previewMonitor = null;
            _controllerFailed = true;
            _generation++;
            _responsePageVersion++;
            _responses.PageChanged();
            _navigationComplete = false;
            _agentPageReady = false;
            _loadingNavigation = null;
            _gameStartupPending = false;
            _gameStartupPhase = "failed";
            _themeRevision++;
            _appliedTheme = null;
            _engineStorage.End();
            _uploadProgress.Hide();
            _initialized.TrySetResult(false);
            StopResourceCapture();
            ReleaseController(controller);
            DiagnosticErrorEvt?.Invoke(error);
            if (_aiOrigins.Count > 0)
                RecoverAgentPage(error);
            else
                FailedEvt?.Invoke("The embedded browser stopped. Reopen this game to reconnect; committed changes are kept.");
            PreviewStateChangedEvt?.Invoke();
        }

        private void RecoverAgentPage(Exception error)
        {
            // One replacement per outage. Only a sustained connection earns another attempt.
            if (_agentConnected.Elapsed >= TimeSpan.FromMinutes(1))
                _agentRecoveryUsed = false;
            _agentConnected.Reset();

            _pendingUrl = _reportedAgentPage
                ?? _pendingUrl;

            if (_agentRecoveryUsed || _pendingUrl == null)
            {
                AgentConnectionError = error.Message;
                AgentConnectionChangedEvt?.Invoke();
                return;
            }

            _agentRecoveryUsed = true;
            var generation = _generation;
            // Leave the failed WebView callback before creating its replacement.
            Dispatcher.UIThread.Post(() =>
            {
                if (generation == _generation)
                    RestartFailedController();
            }, DispatcherPriority.Background);
        }

        public void ReloadAgentPage(Uri website)
        {
            if (_controllerFailed)
                Reload();
            else
                Navigate(website);
        }

        private bool IsAiSource(string source)
        {
            return BrowserSourcePolicy.IsAiSource(source)
                || (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo.Length == 0
                    && _aiOrigins.Contains(uri.GetLeftPart(UriPartial.Authority)));
        }

        public void Navigate(Uri uri)
        {
            ArgumentNullException.ThrowIfNull(uri);

            if (uri.IsAbsoluteUri == false || (uri.Scheme != "https" && uri.Scheme != "http"))
                throw new ArgumentException(
                    "An absolute HTTP or HTTPS address is required.", nameof(uri));

            _pendingUrl = uri.AbsoluteUri;
            if (_resourcePreview != null)
                PreviewLoadingChangedEvt?.Invoke(true);
            if (_controllerFailed)
            {
                RestartFailedController();

                return;
            }

            UpdateController(controller => controller.CoreWebView2.Navigate(_pendingUrl));
        }

        public void SetMuted(bool muted)
        {
            _muted = muted;

            UpdateController(controller =>
            {
                var core = controller.CoreWebView2;
                core.IsMuted = muted || _projectInactive || _agentInactive;
                if (_projectFiles != null && IsStudioSource(core.Source))
                    core.PostWebMessageAsJson(JsonSerializer.Serialize(new { channel = "gamestudio.audio/v1", muted, volume = _gameVolume }));
            });
        }

        public async Task SetProjectBusyAsync(bool busy, bool changesAtRisk)
        {
            // Replaying shell state on activation must never overwrite native file admission.
            if ((_projectBusy == busy && _projectChangesAtRisk == changesAtRisk) || _controller == null || _projectInactive)
            {
                _projectBusy = busy;
                _projectChangesAtRisk = changesAtRisk;
                return;
            }

            _projectBusy = busy;
            _projectChangesAtRisk = changesAtRisk;

            var value = busy
                ? "true"
                : "false";

            var risk = changesAtRisk
                ? "true"
                : "false";

            await _controller.CoreWebView2.ExecuteScriptAsync("window.gameStudioShell?.setBusy(" + value + "," + risk + ")");
        }

        public void SetNativePresentation(bool fullscreen)
        {
            _presentation = fullscreen;
            if (fullscreen && _controller != null)
                _controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        }

        public void SetApplicationFullscreen(bool fullscreen)
            => _applicationFullscreen = fullscreen;

        public async Task SetPresentationAsync(bool fullscreen)
        {
            SetNativePresentation(fullscreen);

            if (_controller != null)
            {
                var value = fullscreen
                    ? "true"
                    : "false";

                await _controller.CoreWebView2.ExecuteScriptAsync("window.gameStudioShell?.setPresentation(" + value + ")");
            }
        }

        public void Reload()
        {
            if (_isolatedGame && (_previewStopped || _previewStopping))
                return;
            if (_controllerFailed)
            {
                _pendingUrl = _reportedAgentPage
                    ?? _pendingUrl;

                RestartFailedController();

                return;
            }

            UpdateController(controller => controller.CoreWebView2.Reload());
        }

        private void RestartFailedController()
        {
            if (_controllerFailed == false || _engineClosing || _window == IntPtr.Zero)
                return;

            if (_isolatedGame)
            {
                _ = ObservePreviewRetryAsync();

                return;
            }

            _controllerFailed = false;
            AgentConnectionError = null;
            AgentConnectionChangedEvt?.Invoke();
            _initializationStarted = false;
            _initialized = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            StartBrowser();
        }

        private async Task ObservePreviewRetryAsync()
        {
            try
            {
                await RetryPreviewAsync();
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                WarningEvt?.Invoke(
                    "The preview could not restart. Its project and agent pages remain open.");
            }
        }

        public Task StopPreviewAsync()
        {
            if (_isolatedGame == false)
                throw new InvalidOperationException(
                    "Only a privately owned game preview can be stopped independently.");
            if (_previewStopping || _previewStopped)
                return _previewStop;

            _previewStopping = true;
            PreviewStateChangedEvt?.Invoke();
            _previewStop = StopPreviewCoreAsync();

            return _previewStop;
        }

        private async Task StopPreviewCoreAsync()
        {
            try
            {
                // Admission stops first. Already admitted native work still owns its normal drain.
                while (_nativeEnginePending != 0 || _awakeOperations != 0)
                    await Task.Delay(25);

                await _initializationTask;
                if (_engineClosing)
                    return;

                _previewStopped = true;
                _previewMonitor?.Dispose();
                _previewMonitor = null;
                var controller = _controller;
                _controller = null;
                _generation++;
                _responsePageVersion++;
                _responses.PageChanged();
                _projectRefreshVersion++;
                _gameStartupPending = false;
                _gameStartupPhase = "idle";
                _gameStartupSession = "";
                _gameEditorMode = false;
                _engineStorage.End();
                _suspensionTail = Task.CompletedTask;
                ProjectRefresh = Task.CompletedTask;
                _pendingCapture = null;
                _initialized.TrySetResult(false);

                var process = _previewProcess;
                _previewProcess = null;

                try
                {
                    try
                    {
                        if (process != null)
                            await process.StopAsync();
                    }
                    finally
                    {
                        ReleaseController(controller);
                    }
                    if (process != null)
                        await process.ProfileCleanup;
                }
                finally
                {
                    process?.Dispose();
                }
            }
            finally
            {
                _previewStopping = false;
                PreviewStateChangedEvt?.Invoke();
            }
        }

        public async Task RetryPreviewAsync()
        {
            await StopPreviewAsync();
            if (_engineClosing)
                return;

            _previewStopped = false;
            _previewUnresponsive = false;
            _controllerFailed = false;
            _initializationStarted = false;
            _initialized = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            StartBrowser();
            PreviewStateChangedEvt?.Invoke();
        }

        private void StartBrowser()
        {
            if (_window == IntPtr.Zero || _initializationStarted || _previewStopped || _previewStopping || _engineClosing || WebViewsDisabled)
                return;

            _initializationStarted = true;
            _initializationTask = InitializeBrowserAsync(_window, ++_generation);
            if (BrowserProfilePath.NeedsTemporary(_profilePath, DisposableProfile))
                _initializationTask = GamePreviewProcess.TrackStartupAsync(_initializationTask);
        }

        private void SetPreviewUnresponsive(bool unresponsive)
        {
            if (_previewUnresponsive == unresponsive)
                return;

            _previewUnresponsive = unresponsive;
            PreviewStateChangedEvt?.Invoke();
            PreviewResponsivenessChangedEvt?.Invoke(unresponsive);
        }

        public bool CheckpointBusy { get; set; }

        public async Task ReloadCommittedGameAsync()
        {
            await InvokeEngineShellAsync("beginEngineChange");
            _engineStorage.End();
            _gameStartupSession = "";
            await InvokeEngineShellAsync("finishEngineChange");
            var timeout = Stopwatch.StartNew();
            while (_gameStartupPhase is not ("ready" or "failed") || _gameStartupSession.Length == 0)
            {
                if (timeout.Elapsed > TimeSpan.FromSeconds(30))
                    throw new TimeoutException(
                        "The committed game did not become ready for its snap.");
                await Task.Delay(50);
            }
            // Ready admits gameplay; a short bounded settle also lets first-frame loading fades finish.
            await Task.Delay(1800);
        }

        public async Task<CheckpointDeletionResultDto> DeleteCheckpointAsync(string folder, string identity, bool permanently)
        {
            var files = _projectFiles
                ?? throw new InvalidOperationException(
                    "The game is unavailable.");

            var gate = _engineGate
                ?? throw new InvalidOperationException(
                    "The game operation gate is unavailable.");

            await gate.WaitAsync();

            try { return await Task.Run(() => files.DeleteCheckpoint(folder, identity, permanently)); }
            finally { gate.Release(); }
        }

        public async Task ResetUserSavesAsync(NativeProjectEngine engine, IReadOnlyList<GameRecordDto> reviewed)
        {
            ArgumentNullException.ThrowIfNull(engine);
            ArgumentNullException.ThrowIfNull(reviewed);

            var gate = _engineGate
                ?? throw new InvalidOperationException("The game is unavailable.");

            await gate.WaitAsync();

            try
            {
                if (ReferenceEquals(engine, _projectFiles?.Engine) == false || engine.IsClosing || _projectChangesAtRisk)
                    throw new InvalidOperationException("Finish editing and reopen User saves.");

                await engine.PrivateRecords.ResetUserSavesAsync(reviewed);
                engine.NotifyUserSavesChanged();
                _engineStorage.End();
                _gameStartupSession = "";
                _gameEditorMode = false;
                await InvokeEngineShellAsync("beginEngineChange");

                await InvokeEngineShellAsync("finishEngineChange");
            }
            finally { gate.Release(); }
        }

        public async Task CheckpointOperationAsync(string? restoreFolder, string tag, string description, byte[] screenshot, string identity)
        {
            var files = _projectFiles
                ?? throw new InvalidOperationException(
                    "The game is unavailable.");

            var gate = _engineGate
                ?? throw new InvalidOperationException(
                    "The game operation gate is unavailable.");

            if (PrepareProjectRenameEvt != null)
                await PrepareProjectRenameEvt();

            await gate.WaitAsync();

            try
            {
                _engineStorage.End();
                _gameStartupSession = "";
                _gameEditorMode = false;
                await InvokeEngineShellAsync("beginEngineChange");

                await Task.Run(() => files.CheckpointOperation(restoreFolder, tag, description, screenshot, identity));
            }
            finally
            {
                try
                {
                    ProjectChangedEvt?.Invoke();
                    CheckpointBusy = false;
                    await InvokeEngineShellAsync("finishEngineChange");
                }
                finally { gate.Release(); }
            }
        }

        public async Task RenameProjectAsync(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            var files = _projectFiles
                ?? throw new InvalidOperationException(
                    "The game is unavailable.");

            if (name == files.State.Name)
                return;

            var gate = _engineGate
                ?? throw new InvalidOperationException(
                    "The game operation gate is unavailable.");

            if (PrepareProjectRenameEvt != null)
                await PrepareProjectRenameEvt();

            await gate.WaitAsync();

            try
            {
                _engineStorage.End();
                await InvokeEngineShellAsync("beginEngineChange");

                await Task.Run(() => files.Rename(name));
            }
            finally
            {
                try
                {
                    ProjectChangedEvt?.Invoke();
                    await InvokeEngineShellAsync("finishEngineChange");
                }
                finally
                {
                    gate.Release();
                }
            }
        }

        public void EnableProjectBridge(ProjectFilesProxy files, StudioContent content, SemaphoreSlim? engineGate = null)
        {
            ArgumentNullException.ThrowIfNull(files);
            ArgumentNullException.ThrowIfNull(content);

            if (_window != IntPtr.Zero || _agentWorking || _previewContent != null)
                throw new InvalidOperationException(
                    "Configure the studio bridge before creating its local browser.");

            _projectFiles = files;
            _engineGate = engineGate;
            _engineClosing = false;
            _studioContent = content;
            _studioUri = content.IndexUri;
        }

        public async Task<byte[]> CaptureScreenshotAsync()
        {
            var png = await CapturePngWithBudgetAsync();

            await SaveGamePreviewAsync(png);

            return png;
        }

        private async Task SaveGamePreviewAsync(byte[] png)
        {
            var engine = _projectFiles?.Engine;
            if (engine != null)
            {
                try
                {
                    await new ProjectPreviewStore(engine.Storage).SaveAsync(png);
                }
                catch (Exception error)
                {
                    DiagnosticErrorEvt?.Invoke(error);
                    WarningEvt?.Invoke("Snap captured, but the game preview could not be saved: " + error.Message);
                }
            }
        }

        public async Task<byte[]?> CaptureOptionalScreenshotAsync()
        {
            if (CanCaptureGameScreenshot == false || _pendingCapture is { IsCompleted: false })
                return null;

            try
            {
                var png = await CapturePngWithBudgetAsync();

                await SaveGamePreviewAsync(png);

                return png;
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);

                return null;
            }
        }

        private async Task<byte[]> CapturePngWithBudgetAsync()
        {
            if (_pendingCapture is { IsCompleted: false })
                throw new InvalidOperationException(
                    "A snap is still pending. Stop the preview if it is not responding.");

            var capture = CapturePngAsync();
            _pendingCapture = capture;
            _ = ObserveCaptureAsync(capture);

            try
            {
                return await capture.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (TimeoutException)
            {
                throw new InvalidOperationException(
                    "The preview did not respond to its snap request. Use Stop preview if it remains unresponsive.");
            }
        }

        private async Task ObserveCaptureAsync(Task<byte[]> capture)
        {
            try
            {
                await capture;
            }
            catch (Exception)
            {
                // The caller reports timely failures; a late result is memory only, never snap.png.
            }
        }

        public async Task<GameSnapshotDto> CaptureSavedSnapshotAsync()
        {
            var engine = _projectFiles?.Engine
                ?? throw new InvalidOperationException(
                    "Open a game before taking a snapshot.");

            var png = await CapturePngWithBudgetAsync();

            return await new ProjectSnapshotStore(engine.Storage).CaptureAsync(png);
        }

        private async Task<byte[]> CapturePngAsync()
        {
            if (_projectFiles != null && CanCaptureGameScreenshot == false)
                throw new InvalidOperationException(
                    "The game preview is not ready for a snap. You can still post its project to an agent.");

            var core = _controller?.CoreWebView2
                ?? throw new InvalidOperationException(
                    "The Game Studio browser is not ready.");

            if (_projectFiles != null)
            {
                if (IsStudioSource(core.Source) == false)
                    throw new InvalidOperationException("Open the game before taking its snap.");
                var version = _responsePageVersion;

                const string geometryScript = """
                    (() => {
                      const frame = document.getElementById('gameFrame');
                      if (!frame || frame.hidden || !frame.getClientRects().length) return null;
                      const style = getComputedStyle(frame), rect = frame.getBoundingClientRect();
                      if (style.display === 'none' || style.visibility !== 'visible' || Number(style.opacity) === 0) return null;
                      const ratio = devicePixelRatio || 1;
                      const left = Math.ceil(Math.max(0, rect.left) * ratio) / ratio;
                      const top = Math.ceil(Math.max(0, rect.top) * ratio) / ratio;
                      const right = Math.floor(Math.min(innerWidth, rect.right) * ratio) / ratio;
                      const bottom = Math.floor(Math.min(innerHeight, rect.bottom) * ratio) / ratio;
                      if (right <= left || bottom <= top) return null;
                      return { x: left, y: top, width: right - left, height: bottom - top, viewportWidth: innerWidth, viewportHeight: innerHeight };
                    })()
                    """;

                var geometry = await core.ExecuteScriptAsync(geometryScript);
                using var bounds = JsonDocument.Parse(geometry);
                if (bounds.RootElement.ValueKind != JsonValueKind.Object)
                    throw new InvalidOperationException("The game display is not visible. Nothing was captured.");
                foreach (var key in new[] { "x", "y", "width", "height", "viewportWidth", "viewportHeight" })
                {
                    if (bounds.RootElement.TryGetProperty(key, out var value) == false || value.TryGetDouble(out var number) == false
                        || double.IsFinite(number) == false || number < 0 || (key is not ("x" or "y") && number <= 0))
                        throw new InvalidDataException("The game snap bounds are invalid.");
                }
                if (ReferenceEquals(core, _controller?.CoreWebView2) == false || version != _responsePageVersion || IsStudioSource(core.Source) == false)
                    throw new InvalidOperationException("The game changed before its snap could be captured.");

                using var fullView = new MemoryStream();
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fullView);

                if (ReferenceEquals(core, _controller?.CoreWebView2) == false || version != _responsePageVersion || IsStudioSource(core.Source) == false)
                    throw new InvalidOperationException("The game changed during snap capture.");
                if (await core.ExecuteScriptAsync(geometryScript) != geometry)
                    throw new InvalidOperationException("The game display resized during capture. Try taking the snapshot again.");
                if (ReferenceEquals(core, _controller?.CoreWebView2) == false || version != _responsePageVersion || IsStudioSource(core.Source) == false)
                    throw new InvalidOperationException("The game changed during snap capture.");

                var frame = new Avalonia.Rect(bounds.RootElement.GetProperty("x").GetDouble(), bounds.RootElement.GetProperty("y").GetDouble(),
                    bounds.RootElement.GetProperty("width").GetDouble(), bounds.RootElement.GetProperty("height").GetDouble());

                var viewport = new Avalonia.Size(bounds.RootElement.GetProperty("viewportWidth").GetDouble(), bounds.RootElement.GetProperty("viewportHeight").GetDouble());

                var png = fullView.ToArray();

                return await Task.Run(() => CropGameScreenshot(png, frame, viewport));
            }

            // Resource previews and checkpoint transition covers require their complete browser image.
            using var stream = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);

            return stream.ToArray();
        }

        private static byte[] CropGameScreenshot(byte[] png, Avalonia.Rect frame, Avalonia.Size viewport)
        {
            using var image = SKBitmap.Decode(png)
                ?? throw new InvalidDataException("The game snap could not be decoded.");

            var scaleX = image.Width / viewport.Width;
            var scaleY = image.Height / viewport.Height;
            var left = Math.Clamp((int)Math.Ceiling(frame.Left * scaleX), 0, image.Width);
            var top = Math.Clamp((int)Math.Ceiling(frame.Top * scaleY), 0, image.Height);
            var right = Math.Clamp((int)Math.Floor(frame.Right * scaleX), 0, image.Width);
            var bottom = Math.Clamp((int)Math.Floor(frame.Bottom * scaleY), 0, image.Height);
            if (right <= left || bottom <= top)
                throw new InvalidDataException("The game snap bounds do not contain visible pixels.");

            using var cropped = new SKBitmap();
            if (image.ExtractSubset(cropped, new SKRectI(left, top, right, bottom)) == false)
                throw new InvalidDataException("The game snap could not be cropped.");

            using var output = SKImage.FromBitmap(cropped);

            using var data = output.Encode(SKEncodedImageFormat.Png, 100)
                ?? throw new InvalidDataException("The game snap could not be encoded.");

            return data.ToArray();
        }

        public Task<PostTargetResultDto> FindPostTargetAsync()
            => FindPostTargetCoreAsync(null);

        public Task<PostTargetResultDto> FindPostTargetWithTraceAsync(PostingAttemptTrace trace)
        {
            ArgumentNullException.ThrowIfNull(trace);

            return FindPostTargetCoreAsync(trace);
        }

        private async Task<PostTargetResultDto> FindPostTargetCoreAsync(PostingAttemptTrace? trace)
        {
            var core = _controller?.CoreWebView2;

            if (_projectFiles != null)
                throw new InvalidOperationException(
                    "Only an AI browser can locate a posting input.");
            if (core == null || IsAiSource(core.Source) == false)
                return new PostTargetResultDto("Open the active AI chat before posting.", "{\"reason\":\"page-not-ready-or-eligible\"}");

            var source = core.Source;
            _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);

            var expression = "(" + ComposerFocusScript.FocusComposer + ")(" + JsonSerializer.Serialize(new
            {
                mode = "locate", requireUsableCandidates = DevelopmentSwitches.RequireUsablePromptCandidates
            }) + ")";

            trace?.Mark("devtools-invoking");

            var pending = _postingTransport.SendAsync(() => core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                JsonSerializer.Serialize(new { expression, awaitPromise = true, returnByValue = true })));

            trace?.Mark("devtools-invoked");
            var reply = await pending;
            trace?.Mark("devtools-completed");

            using var document = JsonDocument.Parse(reply);

            if (ReferenceEquals(core, _controller?.CoreWebView2) == false || core.Source != source)
                return new PostTargetResultDto(
                    "The AI page changed. Select its prompt input and try posting again.",
                    "{\"reason\":\"page-or-controller-changed\"}");

            if (document.RootElement.GetProperty("result").TryGetProperty("value", out var value)
                && value.TryGetProperty("found", out var found) && found.ValueKind == JsonValueKind.True
                && value.TryGetProperty("xFraction", out var xValue) && xValue.TryGetDouble(out var x)
                && value.TryGetProperty("yFraction", out var yValue) && yValue.TryGetDouble(out var y)
                && double.IsFinite(x) && double.IsFinite(y) && x >= 0 && x < 1 && y >= 0 && y < 1)
                return new PostTargetResultDto(new Avalonia.Point(x, y));

            if (document.RootElement.TryGetProperty("exceptionDetails", out _))
                throw new InvalidOperationException(
                    "The AI input lookup script failed.");
            if (value.ValueKind != JsonValueKind.Object || value.TryGetProperty("found", out var declined) == false
                || declined.ValueKind != JsonValueKind.False || value.TryGetProperty("diagnostic", out var details) == false)
                throw new InvalidDataException(
                    "The AI input lookup returned an invalid response.");

            var diagnostic = details.GetRawText();

            var message = "Click the AI input you want to use, then try your post again. Nothing has been posted.";

            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("diagnostic", out var detection)
                && detection.TryGetProperty("reason", out var reason)
                && reason.GetString() is "no-exposed-drop-point-on-16px-grid" or "no-exposed-editor-candidate")
            {
                message = "Studio found the AI input, but could not find an exposed place to drop files. "
                    + "Move or dismiss anything covering it, then try again. Nothing has been posted.";
            }

            return new PostTargetResultDto(message, diagnostic);
        }

        private bool HasVisiblePost
            => (_preparingFiles || _postingFiles || _postingText)
                && _postingFeedbackPageVersion == _responsePageVersion
                && _projectInactive == false && _agentInactive == false && base.IsEffectivelyVisible;

        private void RefreshPostingProgress()
        {
            if (HasVisiblePost == false)
            {
                _uploadProgress.Hide();

                return;
            }

            _uploadProgress.SetStatus(_postingText
                ? "Inserting prompt into chat\u2026"
                : _postingFiles
                    ? "Attaching files to chat\u2026"
                    : "Preparing attachments\u2026");

            _uploadProgress.Show(this);
        }

        private async Task ShowPostingProgressAsync()
        {
            RefreshPostingProgress();
            if (HasVisiblePost)
                await _uploadProgress.ShowAsync(this);
        }

        public async Task BeginFilePreparationAsync()
        {
            if (_preparingFiles || _postingFiles || _postingText)
                throw new InvalidOperationException(
                    "This AI page is already preparing or receiving content.");
            _preparingFiles = true;
            _postingFeedbackPageVersion = _responsePageVersion;

            await ShowPostingProgressAsync();
        }

        public void EndFilePreparation()
        {
            _preparingFiles = false;
            if (_postingFiles == false && _postingText == false)
                _uploadProgress.Hide();
        }

        public async Task<bool> PostRequestAsync(IReadOnlyList<string> files, string text, Avalonia.Point target, string? screenshot = null)
        {
            ArgumentNullException.ThrowIfNull(files);
            ArgumentNullException.ThrowIfNull(text);
            if (string.IsNullOrWhiteSpace(text) && files.Count == 0)
                throw new ArgumentException("A prompt or attachment is required.", nameof(text));
            var attachments = files.ToArray();
            if (attachments.Length > ProjectTransfer.MaximumRequestFiles || attachments.Any(string.IsNullOrWhiteSpace)
                || (screenshot != null && (string.IsNullOrWhiteSpace(screenshot) || attachments.Contains(screenshot) == false)))
                throw new ArgumentException("The request attachment list is invalid.", nameof(files));

            var core = _controller?.CoreWebView2
                ?? throw new InvalidOperationException("The AI browser is not ready.");

            var source = core.Source;

            // Preserve order and leave inline media intact by posting the suffix after inserting text.
            var split = Array.FindIndex(attachments, path => path == screenshot
                || Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpeg" or ".jpg" or ".webp" or ".gif");

            if (string.IsNullOrWhiteSpace(text))
            {
                await PostFilesAsync(attachments, target);
                return true;
            }

            var documents = split < 0
                ? attachments
                : attachments.Take(split).ToArray();

            if (documents.Length > 0)
                await PostFilesAsync(documents, target);
            if (ReferenceEquals(core, _controller?.CoreWebView2) == false || core.Source != source)
                throw new InvalidOperationException("The chat page changed before the prompt could be inserted.");
            if (await PostStudioPromptAsync(text, target) == false)
                return false;
            if (split < 0)
                return true;

            // Rich editors can hold images inline. Never replace the prompt after attaching its screenshot.
            try
            {
                if (ReferenceEquals(core, _controller?.CoreWebView2) == false || core.Source != source)
                    throw new InvalidOperationException("The chat page changed before snap attachment.");

                var located = await FindPostTargetAsync();
                if (located.Target is not { } imageTarget)
                    throw new InvalidOperationException(located.Message);
                if (ReferenceEquals(core, _controller?.CoreWebView2) == false || core.Source != source)
                    throw new InvalidOperationException("The chat page changed before snap attachment.");

                await PostFilesAsync(attachments.Skip(split).ToArray(), imageTarget);
            }
            catch (Exception error)
            {
                throw new RequestScreenshotException(error);
            }

            return true;
        }

        public async Task PostFilesAsync(IReadOnlyList<string> files, Avalonia.Point target)
        {
            ArgumentNullException.ThrowIfNull(files);
            var attachments = files.ToArray();

            var core = _controller?.CoreWebView2
                ?? throw new InvalidOperationException(
                    "The AI browser is not ready.");

            var source = core.Source;

            if (_projectFiles != null || IsAiSource(source) == false
                || attachments.Length is < 1 or > ProjectTransfer.MaximumRequestFiles || attachments.Any(string.IsNullOrWhiteSpace)
                || !double.IsFinite(target.X) || !double.IsFinite(target.Y)
                || target.X < 0 || target.X >= 1 || target.Y < 0 || target.Y >= 1)
                throw new InvalidOperationException(
                    "Select the active AI chat before posting attachments.");

            if (_postingFiles || _postingText)
                throw new InvalidOperationException(
                    "This AI page is already receiving a post.");

            _postingFiles = true;
            if (_preparingFiles == false)
                _postingFeedbackPageVersion = _responsePageVersion;

            try
            {
                await ShowPostingProgressAsync();

                var metrics = await _postingTransport.SendAsync(() => core.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}"));
                using var dimensions = JsonDocument.Parse(metrics);
                var viewport = dimensions.RootElement.GetProperty("cssLayoutViewport");
                var x = target.X * viewport.GetProperty("clientWidth").GetDouble();
                var y = target.Y * viewport.GetProperty("clientHeight").GetDouble();
                var data = new { files = attachments, items = Array.Empty<object>(), dragOperationsMask = 1 };

                // Chromium's generic attachment transport; there is no user drag UI or provider-specific code.
                foreach (var type in new[] { "dragEnter", "dragOver", "drop" })
                {
                    if (core.Source != source || ReferenceEquals(core, _controller?.CoreWebView2) == false)
                        throw new InvalidOperationException(
                            "The AI page changed during attachment posting.");

                    await _postingTransport.SendAsync(() => core.CallDevToolsProtocolMethodAsync("Input.dispatchDragEvent",
                        JsonSerializer.Serialize(new { type, x, y, data })));
                }
            }
            finally
            {
                _postingFiles = false;
                if (_preparingFiles == false && _postingText == false)
                    _uploadProgress.Hide();
            }

        }

        public async Task<bool> PostStudioPromptAsync(string text, Avalonia.Point target)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(text);
            var core = _controller?.CoreWebView2;

            if (core == null || _projectFiles != null || IsAiSource(core.Source) == false
                || !double.IsFinite(target.X) || !double.IsFinite(target.Y)
                || target.X < 0 || target.X >= 1 || target.Y < 0 || target.Y >= 1)
                throw new InvalidOperationException(
                    "Select the original AI page before posting text.");

            if (_postingText || _postingFiles)
                throw new InvalidOperationException(
                    "This AI page is already receiving a post.");

            var source = core.Source;
            _postingText = true;
            if (_preparingFiles == false)
                _postingFeedbackPageVersion = _responsePageVersion;

            try
            {
                await ShowPostingProgressAsync();

                _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
                var metrics = await _postingTransport.SendAsync(() => core.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}"));
                using var dimensions = JsonDocument.Parse(metrics);
                var viewport = dimensions.RootElement.GetProperty("cssLayoutViewport");
                var x = target.X * viewport.GetProperty("clientWidth").GetDouble();
                var y = target.Y * viewport.GetProperty("clientHeight").GetDouble();

                var expression = "(" + ComposerFocusScript.FocusComposer + ")(" + JsonSerializer.Serialize(new
                {
                    mode = "replace", x, y, requireUsableCandidates = DevelopmentSwitches.RequireUsablePromptCandidates
                }) + ")";

                for (var attempt = 0; attempt < 8; attempt++)
                {
                    if (ReferenceEquals(core, _controller?.CoreWebView2) == false || core.Source != source)
                        throw new InvalidOperationException(
                            "The AI page changed before the prompt could be inserted.");

                    var focused = await _postingTransport.SendAsync(() => core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                        JsonSerializer.Serialize(new { expression, awaitPromise = true, returnByValue = true })));

                    using var result = JsonDocument.Parse(focused);

                    if (result.RootElement.GetProperty("result").TryGetProperty("value", out var value)
                        && value.TryGetProperty("found", out var found) && found.ValueKind == JsonValueKind.True)
                    {
                        if (ReferenceEquals(core, _controller?.CoreWebView2) == false || core.Source != source)
                            throw new InvalidOperationException(
                                "The AI page changed before text insertion.");

                        await _postingTransport.SendAsync(() => core.CallDevToolsProtocolMethodAsync("Input.insertText",
                            JsonSerializer.Serialize(new { text })));

                        // Native input acknowledgement is the delivery boundary. The user may
                        // immediately send, clear or navigate away from the editor afterwards.
                        return true;
                    }

                    await Task.Delay(150);
                }

                return false;
            }
            finally
            {
                _postingText = false;
                if (_preparingFiles == false && _postingFiles == false)
                    _uploadProgress.Hide();
            }
        }

        public void CloseBrowser()
        {
            _resourceCapture?.Dispose();
            _resourceCapture = null;
            _previewMonitor?.Dispose();
            _previewMonitor = null;
            _previewProcess?.Dispose();
            _previewProcess = null;
            var controller = _controller;
            _controller = null;
            _controllerFailed = false;
            _generation++;
            _postingFeedbackPageVersion = -1;
            _uploadProgress.Hide();
            if (_themeSubscribed)
            {
                StudioTheme.ChangedEvt -= OnThemeChanged;
                _themeSubscribed = false;
            }
            _shellThemeStyles = null;
            _appliedTheme = null;
            _themeRevision++;
            _engineClosing = true;
            _engineStorage.End();
            _responses.Close();
            _diffDownloads.Dispose();
            _initialized.TrySetResult(false);
            FullscreenChangedEvt?.Invoke(false);
            _agentWorking = false;
            _navigationComplete = false;
            _loadingNavigation = null;
            _suspensionDeferred = false;
            ReleaseController(controller);
        }

        public Task<IReadOnlyList<string>> DiscoverPatchesAsync(ProjectPacketDto packet, Func<bool> current, CancellationToken token)
            => _responses.DiscoverPatchesAsync(packet, current, token);

        public Task BeginDiffWatchAsync(ProjectPacketDto packet)
            => _responses.BeginDiffWatchAsync(packet);

        public Task RetryDiffWatchAsync(ProjectPacketDto packet)
            => _responses.RetryDiffWatchAsync(packet);

        public Task StopDiffWatchAsync(string diffId)
            => _responses.StopDiffWatchAsync(diffId);

        public async Task<string?> ReadDiffAsync(string diffId, CancellationToken cancellation)
            => (await ReadDiffCandidatesAsync(diffId, cancellation)).FirstOrDefault();

        public Task<IReadOnlyList<string>> ReadDiffCandidatesAsync(string diffId, CancellationToken cancellation)
            => _responses.ReadDiffCandidatesAsync(diffId, cancellation);

        public Task<string> ReadCodeFromPageAsync(ProjectPacketDto packet, CancellationToken cancellation, Func<bool> isCurrent)
            => _responses.ReadCodeFromPageAsync(packet, cancellation, isCurrent);

        public DiffReadContextDto? GetReadContext(string diffId)
            => _responses.GetReadContext(diffId);

        int IProviderResponsePage.Version
            => _responsePageVersion;
        int? IProviderResponsePage.FrameVersion
            => _frameReader?.Version;
        string? IProviderResponsePage.Source
            => _controller?.CoreWebView2.Source;
        bool IProviderResponsePage.CanInteract
            => base.IsVisible && _projectFiles == null && _controller != null && IsAiSource(_controller.CoreWebView2.Source);

        IDiffDownloadSource IProviderResponsePage.BindDownloads(ProjectPacketDto packet, int version, string source)
            => new WatchDownloadSource(this, packet, version, source);

        void IProviderResponsePage.StopReading(string diffId)
        {
            _frameReader?.Stop(diffId);
            _ = AbortBlobDownloadAsync(diffId);
        }

        async Task<JsonElement> IProviderResponsePage.PerformActionAsync(string mode, string diffId, string address,
            string? epoch, Func<bool> current, CancellationToken cancellation)
        {
            var core = _controller?.CoreWebView2;

            // A user gesture is valid only for the selected request, including time spent in the native queue.
            var reply = await _responseReader.ReadAsync(() =>
            {
                if (core == null || !ReferenceEquals(core, _controller?.CoreWebView2) || !current())
                    throw new InvalidOperationException(
                        "The agent page or request changed before reading its code.");

                var options = JsonSerializer.Serialize(new
                {
                    id = diffId, mode, url = address, epoch,
                    expires = DateTimeOffset.UtcNow.AddSeconds(2).ToUnixTimeMilliseconds()
                });

                return core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                    JsonSerializer.Serialize(new
                    {
                        expression = "(" + ResponsePageActionScript.Script + ")(" + options + ")",
                        userGesture = true, returnByValue = true
                    }));
            }, cancellation);

            cancellation.ThrowIfCancellationRequested();
            if (!ReferenceEquals(core, _controller?.CoreWebView2) || !current())
                throw new InvalidOperationException(
                    "The agent page or request changed while reading its code.");

            using var document = JsonDocument.Parse(reply);
            if (document.RootElement.TryGetProperty("exceptionDetails", out _))
                throw new InvalidOperationException(
                    "The page could not operate its code control. Use the page's own Copy button.");

            return document.RootElement.GetProperty("result").GetProperty("value").Clone();
        }

        public void ConfigureResourcePreview(ResourcePreviewContent content)
        {
            ArgumentNullException.ThrowIfNull(content);
            if (_controller != null || _projectFiles != null || _aiOrigins.Count != 0 || _previewContent != null)
                throw new InvalidOperationException(
                    "Configure an isolated resource preview before creating its browser.");
            _previewContent = content;
            _resourcePreview = content.Address;
        }

        internal async Task WaitForCheckpointReadyAsync(CancellationToken cancellation)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            var token = deadline.Token;

            try
            {
                await WhenInitialized.WaitAsync(token);

                var controller = _controller
                    ?? throw new InvalidOperationException(
                        "The checkpoint browser is no longer available.");

                var expected = _previewContent?.DocumentUri.AbsoluteUri
                    ?? throw new InvalidOperationException(
                        "A checkpoint preview must be configured first.");

                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    if (ReferenceEquals(controller, _controller) == false)
                        throw new OperationCanceledException(token);
                    if (controller.CoreWebView2.Source == expected)
                    {
                        var json = await controller.CoreWebView2.ExecuteScriptAsync(
                            "document.documentElement?({phase:document.documentElement.dataset.checkpointPhase||'',reason:document.documentElement.dataset.checkpointReason||''}):null").WaitAsync(token);

                        token.ThrowIfCancellationRequested();
                        if (ReferenceEquals(controller, _controller) == false)
                            throw new OperationCanceledException(token);
                        if (IsCheckpointReady(json))
                            return;
                    }

                    await Task.Delay(100, token);
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested == false)
            {
                throw new TimeoutException(
                    "The checkpoint game did not become ready within 30 seconds.");
            }
        }

        internal static bool IsCheckpointReady(string json)
        {
            ArgumentNullException.ThrowIfNull(json);
            using var status = JsonDocument.Parse(json);
            var root = status.RootElement;
            // Navigation can expose the new URL before its JavaScript context exists.
            if (root.ValueKind == JsonValueKind.Null)
                return false;
            if (root.ValueKind != JsonValueKind.Object
                || root.TryGetProperty("phase", out var phase) == false || phase.ValueKind != JsonValueKind.String)
                throw new InvalidDataException(
                    "The checkpoint returned an invalid startup status.");

            var value = phase.GetString();
            if (value == "failed")
            {
                var reason = root.TryGetProperty("reason", out var detail) && detail.ValueKind == JsonValueKind.String
                    ? detail.GetString()
                    : "No startup reason was supplied.";

                throw new InvalidOperationException("Checkpoint game startup failed: " + reason);
            }
            if (value is not ("" or "loading" or "idle" or "ready"))
                throw new InvalidDataException(
                    "The checkpoint returned an unknown startup phase.");

            return value == "ready";
        }

        public async Task FocusResourcePreviewAsync()
        {
            var controller = _controller;
            if (_resourcePreview == null || controller == null || base.IsEffectivelyVisible == false
                || TopLevel.GetTopLevel(this) is not Window owner || owner.IsActive == false)
                return;

            try
            {
                base.Focus();
                controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
                await controller.CoreWebView2.ExecuteScriptAsync("document.querySelector('iframe,video,audio')?.focus()");
            }
            catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                DiagnosticErrorEvt?.Invoke(error);
                // Navigation or dismissal may retire the controller while focus is being delivered.
                if (ReferenceEquals(controller, _controller) && owner.IsActive)
                    FailedEvt?.Invoke("Could not focus the resource preview: " + error.Message);
            }
        }

        public async Task FocusGameAsync()
        {
            if (_projectFiles == null || _projectInactive || base.IsEffectivelyVisible == false)
                return;

            await WhenInitialized;
            var controller = _controller;
            if (controller == null || _projectInactive || base.IsEffectivelyVisible == false
                || TopLevel.GetTopLevel(this) is not Window owner || owner.IsActive == false
                || IsStudioSource(controller.CoreWebView2.Source) == false)
                return;

            try
            {
                base.Focus();
                controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
                await controller.CoreWebView2.ExecuteScriptAsync(
                    "(() => { const frame = document.getElementById('gameFrame'); if (frame) { frame.focus({preventScroll:true}); frame.contentWindow?.focus(); } })()");
            }
            catch (Exception error) when (error is InvalidOperationException or COMException)
            {
                DiagnosticErrorEvt?.Invoke(error);
                if (ReferenceEquals(controller, _controller) && _projectInactive == false && owner.IsActive)
                    FailedEvt?.Invoke("Could not focus the game: " + error.Message);
            }
        }

        private async Task FocusAppliedGameAsync()
        {
            if (_applyFocusSession == null)
                return;
            if (_projectInactive || base.IsEffectivelyVisible == false || _applyFocusSession != _gameStartupSession
                || _gameStartupPhase is "failed" or "idle")
            {
                _applyFocusSession = null;
                return;
            }
            if (_gameStartupPhase != "ready")
                return;
            _applyFocusSession = null;
            await FocusGameAsync();
        }

        private void ReportAgentPage(string source)
        {
            if (_aiOrigins.Count == 0 || source.Length > 8192
                || Uri.TryCreate(source, UriKind.Absolute, out var address) == false
                || address.Scheme != Uri.UriSchemeHttps || address.UserInfo.Length != 0)
                return;

            var page = address.AbsoluteUri;
            if (_reportedAgentPage == page)
                return;

            _reportedAgentPage = page;
            AgentPageChangedEvt?.Invoke(page);
        }

        public async Task DownloadResourceAsync(string id, Uri target, string destination,
            long maximumBytes, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(target);
            if (_responses.GetPacket(id) is not { } watch)
                throw new InvalidOperationException(
                    "This resource request is no longer listening.");

            var core = _controller?.CoreWebView2
                ?? throw new InvalidOperationException(
                    "The resource browser is unavailable.");

            var version = _responsePageVersion;
            var documentVersion = _resourceDocumentVersion;
            var source = core.Source;

            void EnsureCurrent()
            {
                cancellation.ThrowIfCancellationRequested();

                // Download navigations do not replace the conversation document.
                var changed = target.Scheme == "attachment"
                    ? documentVersion != _resourceDocumentVersion
                    : version != _responsePageVersion;

                if (!_responses.Owns(watch) || _controller?.CoreWebView2 != core
                    || changed || core.Source != source)
                    throw new InvalidOperationException(
                        "The conversation changed during the resource download. Request a fresh delivery in this conversation.");
            }

            EnsureCurrent();
            if (target.Scheme == "attachment")
            {
                await _resourceAttachmentGate.WaitAsync(cancellation);

                try
                {
                    EnsureCurrent();
                    await ResourceAttachmentDownload.ReadAsync(core, target, id, destination, maximumBytes, EnsureCurrent, cancellation);
                }
                finally
                {
                    _resourceAttachmentGate.Release();
                }
            }
            else if (target.Scheme is "http" or "https")
            {
                async Task<string> Cookies(Uri address, CancellationToken token)
                {
                    return await Dispatcher.UIThread.InvokeAsync(async () =>
                    {
                        EnsureCurrent();
                        var cookies = await core.CookieManager.GetCookiesAsync(address.AbsoluteUri).WaitAsync(token);
                        EnsureCurrent();

                        return string.Join("; ", cookies.Where(cookie => cookie.IsSecure == false || address.Scheme == "https")
                            .Select(cookie => cookie.Name + "=" + cookie.Value));
                    });
                }

                using var download = new ResourceDownloadClient(core.Settings.UserAgent);

                await download.DownloadAsync(target, destination, maximumBytes, Cookies, cancellation);
            }
            else
            {
                await ResourceBlobDownload.ReadAsync(core, target, id, destination, maximumBytes, EnsureCurrent, cancellation);
            }
            EnsureCurrent();
        }

        public Task<string> DownloadDiffLinkAsync(Uri target, CancellationToken cancellation)
        {
            var packet = _responses.ActivePacket
                ?? throw new InvalidOperationException(
                    "No diff download is being awaited.");

            return DownloadWatchedLinkAsync(packet, _responsePageVersion,
                _controller?.CoreWebView2.Source
                    ?? "", target, cancellation);
        }

        private async Task<string> DownloadWatchedLinkAsync(ProjectPacketDto watch, int pageVersion,
            string pageSource, Uri target, CancellationToken cancellation)
            => (await ReadWatchedLinkAsync(watch, pageVersion, pageSource, target, cancellation)).Text;

        private async Task<DiffDownloadResultDto> ReadWatchedLinkAsync(ProjectPacketDto watch, int pageVersion,
            string pageSource, Uri target, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(target);

            var core = _controller?.CoreWebView2
                ?? throw new InvalidOperationException(
                    "The response browser is unavailable.");

            var id = watch.DiffId;
            EnsureDownloadCurrent();

            if (target.Scheme is "http" or "https")
            {
                var body = await _diffDownloads.ReadAsync(target, core.Settings.UserAgent, async (address, token) =>
                {
                    EnsureDownloadCurrent();
                    var cookies = await core.CookieManager.GetCookiesAsync(address.AbsoluteUri).WaitAsync(token);
                    EnsureDownloadCurrent();

                    return string.Join("; ", cookies.Where(cookie => cookie.IsSecure == false || address.Scheme == "https")
                        .Select(cookie => cookie.Name + "=" + cookie.Value));
                }, cancellation);

                EnsureDownloadCurrent();

                return body;
            }
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            lifetime.CancelAfter(TimeSpan.FromSeconds(20));
            var json = JsonSerializer.Serialize(new { mode = "read", id, url = target.AbsoluteUri });

            var text = await _blobReader.ReadAsync(() => core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
            {
                expression = "(" + DiffBlobDownload.Script + ")(" + json + ")", awaitPromise = true, returnByValue = true
            })), lifetime.Token);

            using var reply = JsonDocument.Parse(text);
            if (reply.RootElement.TryGetProperty("exceptionDetails", out _) || reply.RootElement.GetProperty("result").TryGetProperty("value", out var value) == false
                || value.GetProperty("ok").GetBoolean() == false)
                throw new InvalidDataException(
                    "The browser could not read the linked file.");

            EnsureDownloadCurrent();

            return new DiffDownloadResultDto(target, value.GetProperty("text").GetString()
                ?? "", value.TryGetProperty("status", out var blobStatus)
                    ? blobStatus.GetInt32()
                    : null,
                value.TryGetProperty("contentType", out var blobType)
                    ? blobType.GetString()
                    : null,
                value.TryGetProperty("bytes", out var blobBytes)
                    ? blobBytes.GetInt64()
                    : null);

            void EnsureDownloadCurrent()
            {
                if (ReferenceEquals(core, _controller?.CoreWebView2) == false
                    || _responsePageVersion != pageVersion || core.Source != pageSource
                    || !_responses.Owns(watch))
                    throw new OperationCanceledException(
                        "The response document or watch changed during download.", cancellation);
            }
        }

        private sealed class WatchDownloadSource : IDiffDownloadSource
        {
            private readonly BrowserView _browser;
            private readonly ProjectPacketDto _watch;
            private readonly int _pageVersion;
            private readonly string _pageSource;

            public WatchDownloadSource(BrowserView browser, ProjectPacketDto watch, int pageVersion, string pageSource)
            {
                _browser = browser
                    ?? throw new ArgumentNullException(nameof(browser));

                _watch = watch
                    ?? throw new ArgumentNullException(nameof(watch));

                _pageVersion = pageVersion;

                _pageSource = pageSource
                    ?? throw new ArgumentNullException(nameof(pageSource));
            }

            public Task<string> DownloadDiffLinkAsync(Uri target, CancellationToken cancellation)
                => _browser.DownloadWatchedLinkAsync(_watch, _pageVersion, _pageSource, target, cancellation);

            public Task<DiffDownloadResultDto> ReadDiffDownloadAsync(Uri target, CancellationToken cancellation)
                => _browser.ReadWatchedLinkAsync(_watch, _pageVersion, _pageSource, target, cancellation);
        }

        private async Task AbortBlobDownloadAsync(string id)
        {
            try
            {
                var core = _controller?.CoreWebView2;
                if (core != null)
                    await core.ExecuteScriptAsync("(" + DiffBlobDownload.Script + ")(" + JsonSerializer.Serialize(new { mode = "stop", id }) + ")");
            }
            catch (Exception)
            {
                // Closing or stalled pages need no further browser interaction.
            }
        }

        public bool ValidatesDuringApply
            => true;

        public async Task<DiffValidationDto> ValidateDiffAsync(string diffId, string patch, CancellationToken cancellation)
        {
            _awakeOperations++;

            try
            {
                _ = UpdateSuspensionAsync();

                return await ValidateProjectDiffAsync(diffId, patch, cancellation);
            }
            finally
            {
                _awakeOperations--;
                _ = UpdateSuspensionAsync();
            }
        }

        private async Task<DiffValidationDto> ValidateProjectDiffAsync(string diffId, string patch, CancellationToken cancellation)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(diffId);
            ArgumentException.ThrowIfNullOrWhiteSpace(patch);
            if (_projectFiles?.NativeEngineEnabled == true && _projectFiles.Engine == null)
                throw new InvalidOperationException(
                    "Close and reopen this game to restore its native engine session. No legacy writer was enabled.");
            if (_projectFiles?.Engine is NativeProjectEngine engine)
                return await engine.ValidateAsync(diffId, patch, cancellation);

            throw new InvalidOperationException(
                "The native project engine is unavailable. Reopen the game.");
        }

        public Task<string> ApplyDiffAsync(string diffId, string patch, string projectName)
            => ApplyAgentDiffAsync(diffId, patch, projectName, null);

        public async Task<string> ApplyAgentDiffAsync(string diffId, string patch, string projectName, HistoryAgentDto? agent)
        {
            _awakeOperations++;

            try
            {
                _ = UpdateSuspensionAsync();
                return await ApplyProjectDiffAsync(diffId, patch, projectName, agent);
            }
            finally
            {
                _awakeOperations--;
                _ = UpdateSuspensionAsync();
            }
        }

        private async Task<string> ApplyProjectDiffAsync(string diffId, string patch, string projectName, HistoryAgentDto? agent)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(diffId);
            ArgumentException.ThrowIfNullOrWhiteSpace(patch);
            ArgumentException.ThrowIfNullOrWhiteSpace(projectName);
            if (_projectFiles?.NativeEngineEnabled == true && _projectFiles.Engine == null)
                throw new InvalidOperationException(
                    "Close and reopen this game to restore its native engine session. No legacy writer was enabled.");
            if (_projectFiles?.Engine is NativeProjectEngine engine)
            {
                if (projectName != engine.Name)
                    throw new InvalidOperationException(
                        "The response belongs to another game.");

                try
                {
                    var prepared = await engine.Session.PreparePatchAsync(diffId, patch, agent: agent);
                    var committed = await CommitEngineChangeAsync(engine, prepared);

                    _applyFocusSession = string.IsNullOrEmpty(_gameStartupSession)
                        ? null
                        : _gameStartupSession;

                    await FocusAppliedGameAsync();

                    return "Patch " + committed.Outcome + ": " + diffId;
                }
                catch (PatchRejectedException error)
                {
                    DiagnosticErrorEvt?.Invoke(error);
                    var rejection = new InvalidDataException(error.Message, error);
                    rejection.Data["contentRejected"] = true;

                    throw rejection;
                }
            }

            throw new InvalidOperationException(
                "The native project engine is unavailable. Reopen the game.");
        }



        public async Task<ProjectMutationResultDto> ChangeHistoryAsync(HistoryDirectionEnum direction, IReadOnlyList<string> names)
        {
            ArgumentNullException.ThrowIfNull(names);

            var engine = _projectFiles?.Engine
                ?? throw new InvalidOperationException(
                    "This game has no native engine.");

            var gate = _engineGate
                ?? throw new InvalidOperationException(
                    "The game operation gate is unavailable.");

            await gate.WaitAsync();

            try
            {
                if (ReferenceEquals(engine, _projectFiles?.Engine) == false)
                    throw new InvalidOperationException(
                        "The game changed before its history operation.");
                var prepared = await engine.Session.PrepareHistoryAsync(direction, names);

                return await CommitEngineChangeAsync(engine, prepared);
            }
            finally
            {
                gate.Release();
            }
        }

        private async Task<ProjectMutationResultDto> CommitEngineChangeAsync(NativeProjectEngine engine, PreparedProjectChange prepared)
        {
            await using var diagnostics = new EngineDiagnosticWatch(engine);
            var replacing = prepared.HasChanges;

            var unavailablePreview = replacing
                && (_isolatedGame || _gameStartupPhase != "ready" || CanCaptureGameScreenshot == false);

            var presentation = false;

            try
            {
                if (replacing)
                {
                    if (ApplicationBusyRequestedEvt != null)
                    {
                        await ApplicationBusyRequestedEvt(true);
                        presentation = true;
                    }
                    _engineStorage.End();
                    _gameStartupSession = "";
                    _gameEditorMode = false;
                    if (unavailablePreview == false)
                        await InvokeEngineShellAsync("beginEngineChange");
                }

                ProjectMutationResultDto result;

                try
                {
                    result = await prepared.CommitAsync();
                }
                catch (ProjectMutationException error) when (error.Result.Outcome == MutationOutcomeEnum.CommittedWithWarning)
                {
                    DiagnosticErrorEvt?.Invoke(error);
                    FailedEvt?.Invoke("The change committed with a recovery warning: " + error.Message);
                    result = error.Result;
                }

                await engine.AfterCommitAsync();

                return result;
            }
            finally
            {
                prepared.Dispose();

                try
                {
                    await prepared.Completion;
                }
                catch (Exception error)
                {
                    DiagnosticErrorEvt?.Invoke(error);
                    // CommitAsync already carries the typed outcome. Do not replace it with cleanup noise.
                    FailedEvt?.Invoke("Project operation cleanup reported a problem: " + error.Message);
                }

                if (replacing)
                {
                    try
                    {
                        if (unavailablePreview)
                        {
                            var previous = ProjectRefresh;
                            ProjectRefresh = RefreshUnavailablePreviewAsync(previous, ++_projectRefreshVersion);
                        }
                        else
                        {
                            await InvokeEngineShellAsync("finishEngineChange");
                        }
                    }
                    catch (Exception error)
                    {
                        DiagnosticErrorEvt?.Invoke(error);
                        FailedEvt?.Invoke("The game display could not reload after processing. Check History before retrying: " + error.Message);
                    }

                    try
                    {
                        await engine.RefreshHistoryAsync(true);
                    }
                    catch (Exception error)
                    {
                        DiagnosticErrorEvt?.Invoke(error);
                        FailedEvt?.Invoke("History could not refresh after processing: " + error.Message);
                    }
                }
                if (presentation && ApplicationBusyRequestedEvt != null)
                {
                    try
                    {
                        await ApplicationBusyRequestedEvt(false);
                    }
                    catch (Exception error)
                    {
                        DiagnosticErrorEvt?.Invoke(error);
                        FailedEvt?.Invoke("The operation finished, but its screen cover could not close: " + error.Message);
                    }
                }
            }
        }

        private async Task InvokeEngineShellAsync(string method)
        {
            var core = _controller?.CoreWebView2;
            if (core == null || IsStudioSource(core.Source) == false)
                return;

            var expression = "(async()=>{const shell=window.gameStudioShell;if(typeof shell?." + method
                + "!=='function')throw new Error('Reload Studio to enable the native engine adapter.');await shell." + method + "();})()";

            var reply = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                JsonSerializer.Serialize(new { expression, awaitPromise = true, returnByValue = true }));

            using var document = JsonDocument.Parse(reply);
            if (document.RootElement.TryGetProperty("exceptionDetails", out _))
                throw new InvalidOperationException(
                    "The trusted game display did not complete its refresh.");
        }

        private async Task RefreshUnavailablePreviewAsync(Task previous, long version)
        {
            var controller = _controller;
            var generation = _generation;
            var page = _responsePageVersion;

            try
            {
                await previous;
                if (_previewStopping || _previewStopped || version != _projectRefreshVersion || generation != _generation || page != _responsePageVersion)
                    return;
                if (_controllerFailed && _isolatedGame == false)
                {
                    Reload();

                    return;
                }
                if (controller == null || _controllerFailed)
                    return;

                await InvokeEngineShellAsync("beginEngineChange");
                if (_previewStopping || _previewStopped || version != _projectRefreshVersion || generation != _generation
                    || page != _responsePageVersion || ReferenceEquals(controller, _controller) == false)
                    return;

                await InvokeEngineShellAsync("finishEngineChange");
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                if (version == _projectRefreshVersion && generation == _generation && ReferenceEquals(controller, _controller))
                    WarningEvt?.Invoke(
                        "The game preview could not reload. Its source and History remain available for repair.");
            }
        }

        private async Task<object?> EngineRequestAsync(JsonElement options, int pageVersion)
        {
            var files = _projectFiles;

            var engine = files?.Engine
                ?? throw new InvalidOperationException(
                    "The native project engine is unavailable.");

            var command = options.GetProperty("command").GetString();
            if (options.GetProperty("projectName").GetString() != engine.Name)
                throw new InvalidOperationException(
                    "The request belongs to another game.");

            var gate = _engineGate
                ?? throw new InvalidOperationException(
                    "The game operation gate is unavailable.");

            // Receipt acknowledgements have no filesystem work. They must not queue behind
            // mutations whose receipt capacity they release; the protocol still validates identity.
            if (_engineClosing == false && command == "storage" && options.TryGetProperty("ack", out var ackHint)
                && ackHint.ValueKind == JsonValueKind.True)
            {
                var acknowledgement = await _engineStorage.AcceptAsync(options.GetProperty("json").GetString()!);
                if (acknowledgement == null)
                    return null;
                if (acknowledgement.Request.Action != "ack")
                    throw new ArgumentException(
                        "Only a validated receipt acknowledgement can bypass the mutation queue.");

                var acknowledged = _engineStorage.Acknowledge(acknowledgement);

                return await _engineStorage.CompleteAsync(acknowledgement, true, JsonSerializer.Serialize(new { acknowledged }));
            }

            using var checkpointRequest = command == "storage" && options.TryGetProperty("json", out var checkpointJson)
                ? JsonDocument.Parse(checkpointJson.GetString()!)
                : null;

            var checkpointWrite = checkpointRequest?.RootElement.GetProperty("action").GetString() is "save" or "delete";
            if (CheckpointBusy && checkpointWrite)
                throw new InvalidOperationException(
                    "Checkpoint operation in progress; this request was not applied.");
            if (_engineClosing || _previewStopping || _previewStopped || _nativeEnginePending >= 32)
                throw new InvalidOperationException(
                    "The game is closing or its native operation queue is full.");
            _nativeEnginePending++;
            var controllerGeneration = _generation;
            var entered = false;
            var saving = false;

            try
            {
                await gate.WaitAsync();
                entered = true;
                if (CheckpointBusy && checkpointWrite)
                    throw new InvalidOperationException(
                        "Checkpoint operation in progress; this request was not applied.");
                if (_engineClosing || controllerGeneration != _generation
                    || ReferenceEquals(engine, files?.Engine) == false || pageVersion != _responsePageVersion)
                    throw new InvalidOperationException(
                        "The game page changed before the operation began.");

                if (command == "storage")
                {
                    if (StorageBusyRequestedEvt?.Invoke(true) == false)
                        throw new InvalidOperationException(
                            "The game is closing; no new operation was started.");
                    saving = true;
                    _awakeOperations++;

                    _ = UpdateSuspensionAsync();
                }

                switch (command)
                {
                    case "storage":
                    {
                        await using var storageDiagnostics = new EngineDiagnosticWatch(engine);

                        return await EngineStorageAsync(engine, options.GetProperty("json").GetString()!);
                    }
                    default:
                        throw new ArgumentException(
                            "Unknown native engine operation.");
                }
            }
            finally
            {
                _nativeEnginePending--;
                if (saving)
                    _awakeOperations--;
                if (entered)
                    gate.Release();
                if (saving)
                {
                    StorageBusyRequestedEvt?.Invoke(false);
                    _ = UpdateSuspensionAsync();
                }
            }
        }

        private async Task<string?> EngineStorageAsync(NativeProjectEngine engine, string json)
        {
            StorageRequestContextDto? context = null;
            var dataCommitted = false;

            try
            {
                context = await _engineStorage.AcceptAsync(json);
                if (context == null)
                    return null;

                var admission = _engineStorage.Begin(context);
                if (admission.Status == StorageAdmissionEnum.Replay)
                    return admission.ReplyJson;
                if (admission.Status != StorageAdmissionEnum.Run)
                    return null;

                object? value;
                if (context.Request.Action == "ack")
                    value = new { acknowledged = _engineStorage.Acknowledge(context) };
                else
                    value = await NativeEngineWire.StorageAsync(engine, context.Request, true, _projectChangesAtRisk,
                        _gameEditorMode, () => dataCommitted = true);

                var resultJson = await Task.Run(() => JsonSerializer.Serialize(value, StorageJson));

                return await _engineStorage.CompleteAsync(context, true, resultJson);
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);

                var code = error is StorageProtocolException protocol
                    ? protocol.Code
                    : error is UnauthorizedAccessException
                        ? "read-only"
                        : error is RecordConflictException
                            ? "revision-conflict"
                            : "storage-error";

                if (context?.Request.Kind == "data" && context.Request.Action is "save" or "delete")
                {
                    var outcome = (error as ProjectMutationException)?.Result.Outcome;
                    if (dataCommitted || outcome is MutationOutcomeEnum.CommittedWithWarning or MutationOutcomeEnum.RecoveryRequired)
                    {
                        // Existing games reconcile this code by reading the saved revision and payload.
                        code = "unconfirmed";
                        WarningEvt?.Invoke(outcome == MutationOutcomeEnum.RecoveryRequired
                            ? "Game data needs recovery. Checking the saved version."
                            : "Game data committed with a warning. Checking the saved version.");
                    }
                }

                var failure = new { code, message = error.Message, currentRevision = (error as RecordConflictException)?.CurrentRevision };
                if (context != null)
                    return await _engineStorage.CompleteAsync(context, false, JsonSerializer.Serialize(failure, BridgeJson));

                var sessionId = _gameStartupSession;

                return await Task.Run(() =>
                {
                    using var document = JsonDocument.Parse(json);
                    var request = document.RootElement;
                    if (request.GetProperty("sessionId").GetString() != sessionId)
                        return null;

                    return JsonSerializer.Serialize(new
                    {
                        channel = StorageRequestPolicy.Channel, sessionId,
                        requestId = request.GetProperty("requestId").GetString(), ok = false, error = failure
                    }, BridgeJson);
                });
            }
        }

        async Task<JsonElement> IProviderResponsePage.ReadResponseAsync(object options, CancellationToken cancellation)
        {
            var core = _controller?.CoreWebView2;

            if (_projectFiles != null || core == null || Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) == false
                || IsAiSource(core.Source) == false)
                throw new InvalidOperationException(
                    "Response monitoring is only available on a supported AI page.");

            var origin = uri.GetLeftPart(UriPartial.Authority);

            var frames = _frameReader
                ?? throw new InvalidOperationException(
                    "The AI frame reader is unavailable.");

            var reply = await _responseReader.ReadAsync(() =>
            {
                if (ReferenceEquals(core, _controller?.CoreWebView2) == false
                    || Uri.TryCreate(core.Source, UriKind.Absolute, out var source) == false
                    || source.GetLeftPart(UriPartial.Authority) != origin)
                    throw new InvalidOperationException(
                        "The AI page changed before its response could be read.");

                return frames.ReadAsync(options, cancellation);
            }, cancellation);

            cancellation.ThrowIfCancellationRequested();

            if (ReferenceEquals(core, _controller?.CoreWebView2) == false
                || Uri.TryCreate(core.Source, UriKind.Absolute, out var current) == false
                || current.GetLeftPart(UriPartial.Authority) != origin)
                throw new InvalidOperationException(
                    "The AI page changed while monitoring its response.");

            var frameVersion = frames.Version;

            var parsed = await Task.Run(() =>
            {
                using var document = JsonDocument.Parse(reply);

                return document.RootElement.ValueKind == JsonValueKind.Object
                    ? document.RootElement.Clone()
                    : JsonSerializer.SerializeToElement(new { status = "waiting" });
            }, cancellation);

            cancellation.ThrowIfCancellationRequested();
            if (ReferenceEquals(core, _controller?.CoreWebView2) == false
                || Uri.TryCreate(core.Source, UriKind.Absolute, out var parsedSource) == false
                || parsedSource.GetLeftPart(UriPartial.Authority) != origin)
                throw new InvalidOperationException(
                    "The AI page changed while decoding its response.");

            if (frames.Version != frameVersion)
                return JsonSerializer.SerializeToElement(new { status = "scanning" });

            return parsed;
        }

        protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
        {
            ArgumentNullException.ThrowIfNull(parent);

            if (WebViewsDisabled)
                return base.CreateNativeControlCore(parent);

            _engineClosing = false;

            // Install themed painting before the native child can become visible.
            _window = CreateWindowEx(0, "STATIC", "", 0x42000000, 0, 0, 1, 1,
                parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

            if (_window == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            if (SetWindowSubclass(_window, _procedure, 1, UIntPtr.Zero) == false)
            {
                DestroyWindow(_window);
                _window = IntPtr.Zero;

                throw new Win32Exception(
                    "Could not attach the browser resize handler.");
            }

            if (_themeSubscribed == false)
            {
                StudioTheme.ChangedEvt += OnThemeChanged;
                _themeSubscribed = true;
            }
            ShowWindow(_window, 5);
            _initializationStarted = false;
            if (_isolatedGame == false || _projectInactive == false)
                StartBrowser();

            return new PlatformHandle(_window, "HWND");
        }

        protected override void DestroyNativeControlCore(IPlatformHandle control)
        {
            ArgumentNullException.ThrowIfNull(control);
            if (WebViewsDisabled)
            {
                base.DestroyNativeControlCore(control);

                return;
            }

            CloseBrowser();
            RemoveWindowSubclass(control.Handle, _procedure, 1);
            DestroyWindow(control.Handle);
            _window = IntPtr.Zero;
            _cornerMask.Reset();
            _holderCornerMask.Reset();
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            if (change.Property == IsVisibleProperty)
                UpdateControllerVisibility();
        }

        private static bool IsDisconnected(Exception error)
            => error is COMException { HResult: unchecked((int)0x80010108) }
                || error is InvalidOperationException { InnerException: COMException { HResult: unchecked((int)0x80010108) } };

        // Retry only before navigation. A disconnected environment cannot create another controller.
        private static async Task<CoreWebView2Controller?> StartAgentControllerAsync(
            Func<Task<CoreWebView2Controller?>> create, Func<bool> current, Action<Exception> report)
        {
            for (var attempt = 0; current(); attempt++)
            {
                try
                {
                    return await create();
                }
                catch (Exception error) when (attempt < 2 && IsDisconnected(error))
                {
                    report(error);
                    if (!current())
                        return null;

                    await Task.Delay(attempt == 0
                        ? 250
                        : 1000);
                }
            }

            return null;
        }

        private bool DisposableProfile
            => _isolatedGame || Path.GetFileName(_profilePath) is "checkpoint-preview" or "engine-bridge"
                or "studio-explorer" or "resource-preview" or "Studio";

        private async Task InitializeBrowserAsync(IntPtr window, int generation)
        {
            if (WebViewsDisabled)
                return;

            var clock = Stopwatch.StartNew();
            var stages = new List<string>();

            string? pendingCache = null;

            try
            {
                var disposable = DisposableProfile;

                var profilePath = await Task.Run(() =>
                {
                    if (disposable == false)
                        Directory.CreateDirectory(_profilePath);

                    var resolved = BrowserProfilePath.Resolve(_profilePath, disposable);
                    if (_isolatedGame || (disposable && resolved != _profilePath))
                        GamePreviewProcess.PrepareProfile(resolved);
                    else if (disposable)
                        Directory.CreateDirectory(resolved);

                    return resolved;
                });

                if (disposable && profilePath != _profilePath)
                    pendingCache = profilePath;

                var privateProfile = _isolatedGame || pendingCache != null;
                stages.Add("profile=" + clock.ElapsedMilliseconds);
                if (generation != _generation || window != _window)
                    return;
                async Task<CoreWebView2Controller?> CreateAsync()
                {
                    var environmentOptions = new CoreWebView2EnvironmentOptions { ExclusiveUserDataFolderAccess = privateProfile };
                    var environmentTask = CoreWebView2Environment.CreateAsync(null, profilePath, environmentOptions);
                    stages.Add("environment-call=" + clock.ElapsedMilliseconds);
                    var environment = await environmentTask;
                    stages.Add("environment-ready=" + clock.ElapsedMilliseconds);

                    if (generation != _generation || window != _window)
                        return null;

                    if (privateProfile && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(environment.UserDataFolder)),
                        Path.TrimEndingDirectorySeparator(Path.GetFullPath(profilePath)), StringComparison.OrdinalIgnoreCase) == false)
                        throw new InvalidOperationException(
                            "The runtime redirected this game's private browser profile. Preview startup was refused to preserve process isolation.");

                    var options = environment.CreateCoreWebView2ControllerOptions();
                    var background = StudioTheme.Background;
                    options.DefaultBackgroundColor = Color.FromArgb(background.A, background.R, background.G, background.B);
                    var controllerTask = environment.CreateCoreWebView2ControllerAsync(window, options);
                    stages.Add("controller-call=" + clock.ElapsedMilliseconds);
                    return await controllerTask;
                }

                var controller = _aiOrigins.Count == 0
                    ? await CreateAsync()
                    : await StartAgentControllerAsync(CreateAsync,
                        () => generation == _generation && window == _window && !_engineClosing,
                        error => DiagnosticErrorEvt?.Invoke(error));

                if (controller == null)
                    return;

                stages.Add("controller-ready=" + clock.ElapsedMilliseconds);
                if (privateProfile && (_isolatedGame == false || generation != _generation || window != _window))
                {
                    // Keep the exit subscription for cleanup without retaining a process control handle.
                    using var cache = new GamePreviewProcess(controller.CoreWebView2, profilePath, profilePath != _profilePath);
                    pendingCache = null;
                    cache.CleanupFailedEvt += error => DiagnosticErrorEvt?.Invoke(error);
                }

                if (generation != _generation || window != _window)
                {
                    CleanupClosedController(controller.Close);

                    return;
                }

                _agentStall.Reset();
                _controller = controller;

                if (_isolatedGame)
                {
                    _previewProcess?.Dispose();
                    _previewProcess = new GamePreviewProcess(controller.CoreWebView2, profilePath, profilePath != _profilePath);
                    pendingCache = null;
                    _previewProcess.CleanupFailedEvt += error => DiagnosticErrorEvt?.Invoke(error);
                    _previewMonitor?.Dispose();
                    _previewMonitor = new GamePreviewMonitor(controller.CoreWebView2) { Active = _projectInactive == false };

                    _previewMonitor.ResponsivenessChangedEvt += unresponsive =>
                    {
                        if (ReferenceEquals(controller, _controller) == false)
                            return;

                        SetPreviewUnresponsive(unresponsive);
                    };

                    _previewMonitor.FailedEvt += error => DiagnosticErrorEvt?.Invoke(error);
                }

                controller.CoreWebView2.ProcessFailed += (_, args) =>
                {
                    if (ReferenceEquals(controller, _controller) == false)
                        return;
                    if (!_isolatedGame && args.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                        RecordAgentStall();
                    if (_isolatedGame && args.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                    {
                        if (_previewMonitor != null)
                            _previewMonitor.ReportUnresponsive();
                        else
                            SetPreviewUnresponsive(true);
                    }
                    if (_aiOrigins.Count > 0 && args.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                    {
                        RetireController(controller, new InvalidOperationException(
                            "The agent renderer exited: " + args.Reason + "; exit code " + args.ExitCode + "."));
                        return;
                    }
                    if (_isolatedGame && args.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                    {
                        RetireController(controller, new InvalidOperationException(
                            "The game renderer exited: " + args.Reason + "; exit code " + args.ExitCode + "."));

                        return;
                    }
                    if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                    {
                        RetireController(controller, new InvalidOperationException(
                            "The WebView2 browser process exited: " + args.Reason + "; exit code " + args.ExitCode + "."));
                    }
                };

                OnThemeChanged();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                if (generation != _generation || ReferenceEquals(controller, _controller) == false)
                    return;

                controller.CoreWebView2.IsMuted = _muted || _projectInactive || _agentInactive;
                controller.CoreWebView2.Settings.IsWebMessageEnabled = _projectFiles != null;
                if (_resourcePreview != null)
                {
                    var previewContent = _previewContent
                        ?? throw new InvalidOperationException(
                            "The resource preview content is unavailable.");

                    _previewTransport = new ResourcePreviewTransport(controller.CoreWebView2, previewContent, message => FailedEvt?.Invoke(message));
                    _previewTransport.DiagnosticErrorEvt += error => DiagnosticErrorEvt?.Invoke(error);
                    controller.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                    controller.CoreWebView2.NewWindowRequested += (_, args) => args.Handled = true;
                    controller.CoreWebView2.DownloadStarting += (_, args) => args.Cancel = true;

                    controller.CoreWebView2.NavigationStarting += (_, args) =>
                    {
                        args.Cancel = previewContent.IsOrigin(args.Uri) == false;
                    };
                }
                AttachResourceCapture();
                ResizeBrowser();
                UpdateControllerVisibility();
                stages.Add("settings=" + clock.ElapsedMilliseconds);

                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                if (generation != _generation || ReferenceEquals(controller, _controller) == false)
                    return;

                controller.CoreWebView2.ContentLoading += (_, _) =>
                {
                    if (ReferenceEquals(controller, _controller))
                        _resourceDocumentVersion++;
                };

                var navigationClock = new Stopwatch();

                controller.CoreWebView2.NavigationStarting += (_, args) =>
                {
                    if (ReferenceEquals(controller, _controller) == false)
                        return;

                    _agentStall.Reset();
                    navigationClock.Restart();
                    _responsePageVersion++;
                    _responses.PageChanged();
                    _uploadProgress.Hide();
                    _shellThemeStyles = null;
                    _appliedTheme = null;
                    _themeRevision++;
                    _wrapperHostSessionId = Guid.NewGuid().ToString("N");
                    _navigationComplete = false;
                    _agentPageReady = false;
                    _loadingNavigation = args.NavigationId;
                    if (_resourcePreview != null && args.Cancel == false)
                        PreviewLoadingChangedEvt?.Invoke(true);
                    _gameStartupPending = _projectFiles != null && IsStudioSource(args.Uri);
                    _gameStartupVersion = 0;
                    _gameModeVersion = 0;
                    _gameEditorMode = false;
                    _gameStartupSession = "";
                    _gameEditorMode = false;
                    _engineStorage.End();
                    _gameStartupClock.Restart();
                    _suspensionDeferred = false;
                };

                controller.CoreWebView2.NavigationCompleted += async (_, args) =>
                {
                    try
                    {
                        if (ReferenceEquals(controller, _controller) == false || _loadingNavigation != args.NavigationId)
                            return;

                        _navigationComplete = true;
                        _loadingNavigation = null;
                        _agentPageReady = args.IsSuccess;
                        if (args.IsSuccess)
                        {
                            if (_aiOrigins.Count > 0 && !_agentConnected.IsRunning)
                                _agentConnected.Start();
                            ReportAgentPage(controller.CoreWebView2.Source);
                        }

                        await ApplyShellThemeAsync();
                        if (_resourcePreview != null)
                        {
                            PreviewLoadingChangedEvt?.Invoke(false);
                            if (args.IsSuccess == false)
                                FailedEvt?.Invoke("Resource navigation failed: " + args.WebErrorStatus);
                        }
                        if (_gameStartupPending)
                            GameStartupChangedEvt?.Invoke("Document navigation completed after " + navigationClock.ElapsedMilliseconds
                                + " ms; game startup pending. Inactive suspension remains blocked.");
                        if (_projectSessionId != null || _aiOrigins.Count != 0)
                            await UpdateSuspensionAsync();
                    }
                    catch (Exception error)
                    {
                        if (IsClosedController(error))
                            RetireController(controller, error);
                        else
                        {
                            DiagnosticErrorEvt?.Invoke(error);
                            if (ReferenceEquals(controller, _controller))
                                FailedEvt?.Invoke("Browser navigation: " + error.Message);
                        }
                    }
                };

                controller.CoreWebView2.SourceChanged += (_, args) =>
                {
                    // SPA thread navigation changes Source without a document NavigationCompleted event.
                    if (ReferenceEquals(controller, _controller) && _agentPageReady && args.IsNewDocument == false)
                        UpdateController(current => ReportAgentPage(current.CoreWebView2.Source));
                };

                controller.AcceleratorKeyPressed += (_, args) =>
                {
                    if ((_presentation || _applicationFullscreen) && args.VirtualKey == 27)
                    {
                        args.Handled = true;
                        if (args.KeyEventKind is CoreWebView2KeyEventKind.KeyDown or CoreWebView2KeyEventKind.SystemKeyDown)
                        {
                            var presentation = _presentation;
                            Dispatcher.UIThread.Post(() =>
                            {
                                if (presentation)
                                    FullscreenChangedEvt?.Invoke(false);
                                else
                                    ApplicationEscapeRequestedEvt?.Invoke();
                            });
                        }
                    }
                };

                if (_projectFiles == null && _resourcePreview == null)
                {
                    _frameReader = new DiffFrameReader(controller.CoreWebView2);
                    _frameReader.DiagnosticErrorEvt += error => DiagnosticErrorEvt?.Invoke(error);
                }

                if (_projectFiles != null && _studioUri != null)
                {
                    var content = _studioContent
                        ?? throw new InvalidOperationException(
                            "The local wrapper content is unavailable.");

                    var core = controller.CoreWebView2;
                    core.AddWebResourceRequestedFilter(content.IndexUri.GetLeftPart(UriPartial.Authority) + "/*", CoreWebView2WebResourceContext.All);

                    core.WebResourceRequested += async (_, request) =>
                    {
                        var deferral = request.GetDeferral();
                        var requestClock = Stopwatch.StartNew();

                        try
                        {
                            var pathAllowed = BrowserSourcePolicy.IsStudioSource(content.IndexUri, request.Request.Uri);
                            var methodAllowed = request.Request.Method is "GET" or "HEAD";

                            var status = pathAllowed == false
                                ? 404
                                : methodAllowed == false
                                    ? 405
                                    : 200;

                            var bytes = status == 200
                                ? await content.ReadAsync()
                                : Array.Empty<byte>();

                            if (ReferenceEquals(controller, _controller) == false)
                                return;

                            var body = request.Request.Method == "HEAD"
                                ? Array.Empty<byte>()
                                : bytes;

                            var reason = status == 200
                                ? "OK"
                                : "Rejected";

                            request.Response = core.Environment.CreateWebResourceResponse(
                                new MemoryStream(body), status, reason,
                                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Length: " + bytes.Length);

                            GameStartupChangedEvt?.Invoke("Local wrapper response prepared after " + requestClock.ElapsedMilliseconds
                                + " ms; status=" + status + "; bytes=" + bytes.Length + ".");
                        }
                        catch (Exception error)
                        {
                            DiagnosticErrorEvt?.Invoke(error);
                            if (ReferenceEquals(controller, _controller))
                            {
                                request.Response = core.Environment.CreateWebResourceResponse(
                                    new MemoryStream(), 500, "Local wrapper unavailable", "Cache-Control: no-store");

                                FailedEvt?.Invoke("Local wrapper: " + error.Message);
                            }
                        }
                        finally
                        {
                            try { deferral.Dispose(); }
                            catch (System.Runtime.InteropServices.COMException) when (ReferenceEquals(controller, _controller) == false)
                            {
                                // Closing the controller invalidates its outstanding resource requests.
                            }
                        }
                    };

                    core.WebMessageReceived += OnProjectMessage;
                    var origin = _studioUri.GetLeftPart(UriPartial.Authority);

                    var script = await Task.Run(() => WrapperBridgeScript.Script.Replace(
                        "EXPECTED_ORIGIN", JsonSerializer.Serialize(origin)));

                    if (generation != _generation || ReferenceEquals(controller, _controller) == false)
                        return;

                    var scriptTask = controller.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(script);
                    stages.Add("bridge-call=" + clock.ElapsedMilliseconds);

                    await scriptTask;
                    stages.Add("bridge-ready=" + clock.ElapsedMilliseconds);

                    if (generation != _generation)
                        return;
                }

                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                if (generation != _generation || ReferenceEquals(controller, _controller) == false)
                    return;

                if (_pendingUrl != null)
                    controller.CoreWebView2.Navigate(_pendingUrl);
                stages.Add("navigation=" + clock.ElapsedMilliseconds);
                _initialized.TrySetResult(true);
                PreviewStateChangedEvt?.Invoke();
            }
            catch (Exception error)
            {
                if (generation == _generation && _aiOrigins.Count > 0 && _controller != null && IsClosedController(error))
                {
                    RetireController(_controller, error);
                    return;
                }

                DiagnosticErrorEvt?.Invoke(error);
                if (generation == _generation)
                {
                    _initialized.TrySetResult(false);
                    _controllerFailed = true;
                    if (_aiOrigins.Count > 0 && _controller != null)
                    {
                        var partial = _controller;
                        _controller = null;
                        StopResourceCapture();
                        ReleaseController(partial);
                    }
                    if (_aiOrigins.Count > 0)
                    {
                        AgentConnectionError = error.Message;
                        AgentConnectionChangedEvt?.Invoke();
                    }
                    else
                        FailedEvt?.Invoke(error.Message);
                    PreviewStateChangedEvt?.Invoke();
                }
            }
            finally
            {
                if (pendingCache != null)
                {
                    try { await GamePreviewProcess.RemoveCacheAsync(pendingCache); }
                    catch (Exception error) { DiagnosticErrorEvt?.Invoke(error); }
                }

                InitializationReport = string.Join(", ", stages) + ", total=" + clock.ElapsedMilliseconds + " ms";
            }
        }

        private bool IsStudioSource(string source)
        {
            return _studioUri != null && BrowserSourcePolicy.IsStudioSource(_studioUri, source);
        }

        private async void OnProjectMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            var controller = _controller;
            var files = _projectFiles;
            var pageVersion = _responsePageVersion;
            string? requestId = null;

            try
            {
                if (controller == null || files == null || ReferenceEquals(sender, controller.CoreWebView2) == false
                    || IsStudioSource(args.Source) == false || IsStudioSource(controller.CoreWebView2.Source) == false)
                    return;

                var message = args.TryGetWebMessageAsString();

                if (message.Length > 64 * 1024 * 1024)
                    return;

                using var document = await Task.Run(() =>
                    JsonDocument.Parse(message, new JsonDocumentOptions { MaxDepth = 128 }));

                if (ReferenceEquals(controller, _controller) == false
                    || IsStudioSource(controller.CoreWebView2.Source) == false)
                    return;

                var request = document.RootElement;

                if (request.GetProperty("channel").GetString() != "gamestudio-project")
                    return;

                var id = request.GetProperty("id").GetString();
                requestId = id;

                var action = request.GetProperty("action").GetString()
                    ?? throw new ArgumentException(
                        "A project action is required.");

                var startupRequestClock = action is "host-startup" or "game-source"
                    ? Stopwatch.StartNew()
                    : null;

                var options = request.GetProperty("options");
                object result;

                if (action == "host-startup")
                {
                    var engine = files.Engine;
                    if (engine == null && files.State.HasProject)
                        throw new InvalidOperationException(
                            "The native game session is unavailable. Close and reopen this game.");

                    result = new
                    {
                        ok = true,
                        value = new
                        {
                            protocol = "gamestudio.wrapper-host/v1",
                            hostSessionId = _wrapperHostSessionId,
                            host = new { name = "Game Studio", kind = "studio" },
                            game = engine == null
                                ? null
                                : new { id = _wrapperHostSessionId, title = engine.Name },
                            modes = new { allowed = new[] { "editor", "published" }, initial = "editor" },
                            storage = new
                            {
                                owner = "host",
                                access = new { data = "read-write", user = "read-write" }
                            },
                            controls = new { reload = true, fullscreen = "host", audio = true },
                            audio = new { muted = _muted, volume = _gameVolume },
                            theme = StudioTheme.Wrapper,
                            ui = new { studioWarnings = "host", modeNotifications = true }
                        }
                    };

                    GameStartupChangedEvt?.Invoke("Wrapper host startup configured; protocol=gamestudio.wrapper-host/v1; session="
                        + _wrapperHostSessionId + "; game=" + (engine?.Name
                            ?? "none") + "; storage=host; initial=editor.");
                }
                else if (action == "game-audio-state")
                {
                    result = new { ok = true, value = new { muted = _muted, volume = _gameVolume } };
                }
                else if (action == "game-audio")
                {
                    var volume = options.GetProperty("volume").GetDouble();
                    var muted = options.GetProperty("muted").GetBoolean();
                    if (double.IsFinite(volume) == false || volume < 0 || volume > 1)
                        throw new ArgumentException(
                            "Game volume must be between zero and one.");

                    _gameVolume = volume;
                    _muted = muted;
                    controller.CoreWebView2.IsMuted = muted || _projectInactive || _agentInactive;
                    result = new { ok = true, value = new { muted, volume } };
                }
                else if (action == "game-reload-ready")
                {
                    var gate = _engineGate
                        ?? throw new InvalidOperationException(
                            "The game operation gate is unavailable.");

                    await gate.WaitAsync();

                    try
                    {
                        if (pageVersion != _responsePageVersion || _projectInactive)
                            throw new InvalidOperationException(
                                "The game changed before its reload.");
                        _engineStorage.End();
                        _gameStartupSession = "";
                        _gameEditorMode = false;
                        result = new { ok = true };
                    }
                    finally
                    {
                        gate.Release();
                    }
                }
                else if (action == "game-fullscreen")
                {
                    if (_projectInactive)
                        throw new InvalidOperationException(
                            "Select this game before entering fullscreen.");
                    FullscreenChangedEvt?.Invoke(true);
                    result = new { ok = true };
                }
                else if (action == "game-source")
                {
                    if (options.GetProperty("hostSessionId").GetString() != _wrapperHostSessionId)
                        throw new InvalidOperationException(
                            "The source request belongs to another wrapper startup session.");

                    var engine = files.Engine;
                    if (engine == null)
                    {
                        if (files.State.HasProject)
                            throw new InvalidOperationException(
                                "The native game session is unavailable. Close and reopen this game.");
                        result = new { ok = true, value = new { name = "", html = "", hostSessionId = _wrapperHostSessionId, gameId = (string?)null, loadId = "empty" } };
                    }
                    else
                    {
                        var sourceReply = await Task.Run(async () =>
                        {
                            var source = await engine.Session.CaptureSourceAsync().ConfigureAwait(false);
                            var bytes = source.CopyHtml();
                            var html = new System.Text.UTF8Encoding(false, true).GetString(bytes);
                            var loadId = Convert.ToHexString(SHA256.HashData(bytes));

                            return new { name = engine.Name, html, hostSessionId = _wrapperHostSessionId, gameId = _wrapperHostSessionId, loadId };
                        });

                        result = new { ok = true, value = sourceReply };
                    }
                }
                else if (action == "engine")
                {
                    try
                    {
                        result = new { ok = true, value = await EngineRequestAsync(options, pageVersion) };
                    }
                    catch (Exception error)
                    {
                        DiagnosticErrorEvt?.Invoke(error);
                        result = new { ok = false, error = new { message = error.Message, contentRejected = error is PatchRejectedException } };
                    }
                }
                else if (action == "game-mode-state")
                {
                    var hostSession = options.GetProperty("hostSessionId").GetString();
                    var session = options.GetProperty("sessionId").GetString();
                    var version = options.GetProperty("version").GetInt64();
                    var mode = options.GetProperty("mode").GetString();
                    if (hostSession != _wrapperHostSessionId || session == null || session.Length > 80
                        || Guid.TryParse(session, out _) == false || version <= 0
                        || mode is not (null or "editor" or "published"))
                        throw new ArgumentException(
                            "Invalid trusted game mode state.");

                    // Well-formed reports from a retired frame cannot change the current mode.
                    var accepted = session == _gameStartupSession && version > _gameModeVersion;
                    if (accepted)
                    {
                        _gameModeVersion = version;
                        _gameEditorMode = mode == "editor";
                    }
                    result = new { ok = true, value = new { accepted } };
                }
                else if (action == "game-startup-state")
                {
                    if (pageVersion != _responsePageVersion)
                        return;

                    var version = options.GetProperty("version").GetInt64();
                    var phase = options.GetProperty("phase").GetString();
                    var session = options.GetProperty("sessionId").GetString();

                    var reason = options.TryGetProperty("reason", out var failureReason)
                        ? failureReason.GetString()
                        : "";

                    if (version <= 0 || phase is not ("loading" or "ready" or "failed" or "idle")
                        || session == null || session.Length > 80
                        || (session.Length > 0 && Guid.TryParse(session, out _) == false)
                        || (phase is "loading" or "ready" && session.Length == 0)
                        || (phase == "idle" && session.Length != 0) || reason == null || reason.Length > 500)
                        throw new ArgumentException(
                            "Invalid trusted game startup state.");

                    var accepted = version > _gameStartupVersion
                        && (phase == "loading" || session == _gameStartupSession);

                    if (accepted)
                    {
                        _gameStartupVersion = version;
                        _gameStartupSession = session;
                        if (phase == "loading")
                        {
                            _gameEditorMode = false;
                            _engineStorage.Launch(session);
                        }
                        else if (phase == "idle")
                        {
                            _gameEditorMode = false;
                            _engineStorage.End();
                        }
                        _gameStartupPhase = phase;
                        _gameStartupPending = phase == "loading";
                        PreviewStateChangedEvt?.Invoke();
                        if (phase == "failed")
                            WarningEvt?.Invoke(
                                "This game could not start. You can still send its project to an agent for repair.");
                        if (_gameStartupPending)
                            _gameStartupClock.Restart();
                        GameStartupChangedEvt?.Invoke("Game startup " + phase + " after " + _gameStartupClock.ElapsedMilliseconds
                            + " ms; session=" + session + "; version=" + version + "; inactive=" + _projectInactive
                            + "; suspension-blocked=" + _gameStartupPending + "; reason=" + reason + ".");

                        await UpdateSuspensionAsync();

                        await FocusAppliedGameAsync();
                    }
                    result = new { ok = true, value = new { accepted } };
                }
                else
                {
                    result = new { ok = false, error = new { message = "This operation is not part of the game wrapper contract." } };
                }

                var response = await Task.Run(() => JsonSerializer.Serialize(
                    new { channel = "gamestudio-project", id, result }, BridgeJson));

                if (ReferenceEquals(controller, _controller) && pageVersion == _responsePageVersion && IsStudioSource(controller.CoreWebView2.Source))
                {
                    controller.CoreWebView2.PostWebMessageAsJson(response);
                    if (startupRequestClock != null)
                        GameStartupChangedEvt?.Invoke("Wrapper startup action " + action + " response queued after "
                            + startupRequestClock.ElapsedMilliseconds + " ms; session=" + _wrapperHostSessionId + ".");
                }
            }
            catch (Exception error)
            {
                if (controller != null && IsClosedController(error))
                {
                    RetireController(controller, error);

                    return;
                }

                DiagnosticErrorEvt?.Invoke(error);
                if (ReferenceEquals(controller, _controller))
                {
                    if (controller != null && pageVersion == _responsePageVersion && requestId != null)
                    {
                        UpdateController(current =>
                        {
                            if (IsStudioSource(current.CoreWebView2.Source))
                            {
                                current.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
                                {
                                    channel = "gamestudio-project", id = requestId,
                                    result = new { ok = false, error = new { message = error.Message } }
                                }, BridgeJson));
                            }
                        });
                    }
                    FailedEvt?.Invoke(error.Message);
                }
            }
        }

        private void OnThemeChanged()
        {
            _appliedTheme = null;
            _themeRevision++;
            var background = StudioTheme.Background;
            UpdateController(controller => controller.DefaultBackgroundColor = Color.FromArgb(background.A, background.R, background.G, background.B));
            if (_window != IntPtr.Zero)
                InvalidateRect(_window, IntPtr.Zero, true);
            _ = ApplyShellThemeAsync();
        }

        private async Task ApplyShellThemeAsync()
        {
            var core = _controller?.CoreWebView2;
            if (core == null || _projectInactive || _navigationComplete == false || _appliedTheme == StudioTheme.Name || IsThemeDocument(core.Source) == false)
                return;

            var revision = ++_themeRevision;
            var page = _responsePageVersion;
            var source = core.Source;
            var theme = StudioTheme.Name;

            try
            {
                var packet = JsonSerializer.Serialize(StudioTheme.Wrapper, BridgeJson);

                var applied = await core.ExecuteScriptAsync(
                    "(() => { if (window !== window.top || location.href !== " + JsonSerializer.Serialize(source)
                    + ") return false; if (typeof window.gameStudioShell?.setTheme !== 'function') return null;"
                    + " return window.gameStudioShell.setTheme(" + packet + "); })()");

                if (revision != _themeRevision || page != _responsePageVersion || ReferenceEquals(core, _controller?.CoreWebView2) == false)
                    return;
                if (applied == "true")
                {
                    _appliedTheme = theme;

                    return;
                }
                if (_projectFiles != null || applied != "null")
                    return;

                // Non-wrapper resource previews retain their existing stylesheet theme adapter.
                if (_shellThemeStyles == null)
                {
                    var styles = await core.ExecuteScriptAsync("Array.from(document.querySelectorAll('style'), item => item.textContent)");
                    if (revision != _themeRevision || page != _responsePageVersion || ReferenceEquals(core, _controller?.CoreWebView2) == false)
                        return;

                    _shellThemeStyles = JsonSerializer.Deserialize<string[]>(styles)
                        ?? Array.Empty<string>();
                }

                var colours = _shellThemeStyles.Select(StudioTheme.Css).ToArray();

                await core.ExecuteScriptAsync("((styles) => { if (window !== window.top || location.href !== " + JsonSerializer.Serialize(source)
                    + ") return; const nodes = document.querySelectorAll('style'); styles.forEach((css, index) => { if (nodes[index]) nodes[index].textContent = css; }); })(" + JsonSerializer.Serialize(colours) + ")");
                if (revision == _themeRevision && page == _responsePageVersion && ReferenceEquals(core, _controller?.CoreWebView2))
                    _appliedTheme = theme;
            }
            catch (Exception error) when (error is COMException or InvalidOperationException)
            {
                DiagnosticErrorEvt?.Invoke(error);
                if (page == _responsePageVersion && ReferenceEquals(core, _controller?.CoreWebView2))
                    WarningEvt?.Invoke("Could not update the Studio wrapper colours: " + error.Message);
            }
        }

        private bool IsThemeDocument(string source)
        {
            if (_projectFiles != null && IsStudioSource(source))
                return true;

            return _resourcePreview != null && Uri.TryCreate(source, UriKind.Absolute, out var uri)
                && uri.GetLeftPart(UriPartial.Authority) == _resourcePreview.GetLeftPart(UriPartial.Authority)
                && uri.AbsolutePath.StartsWith(new Uri(_resourcePreview, "preview/").AbsolutePath, StringComparison.Ordinal);
        }

        private IntPtr ProcessMessage(IntPtr window, uint message, UIntPtr wp, IntPtr lp,
            UIntPtr subclassId, UIntPtr reference)
        {
            if (message == 0x000F)
            {
                if (wp != UIntPtr.Zero)
                    PaintBackground(window, (IntPtr)wp);
                else
                {
                    var context = BeginPaint(window, out var paint);

                    try
                    {
                        PaintBackground(window, context);
                    }
                    finally
                    {
                        EndPaint(window, ref paint);
                    }
                }

                return IntPtr.Zero;
            }
            if (message is 0x0014 or 0x0318 && PaintBackground(window, (IntPtr)wp))
                return message == 0x0014
                    ? new IntPtr(1)
                    : IntPtr.Zero;
            if (message == 5)
                ResizeBrowser();

            return DefSubclassProc(window, message, wp, lp);
        }

        private static bool PaintBackground(IntPtr window, IntPtr context)
        {
            if (context == IntPtr.Zero || GetClientRect(window, out var bounds) == false)
                return false;
            var colour = StudioTheme.Background;
            var brush = CreateSolidBrush((uint)(colour.R | colour.G << 8 | colour.B << 16));
            if (brush == IntPtr.Zero)
                return false;

            try
            {
                return FillRect(context, ref bounds, brush) != 0;
            }
            finally
            {
                DeleteObject(brush);
            }
        }

        private void ResizeBrowser()
        {
            if (_window == IntPtr.Zero || GetClientRect(_window, out var bounds) == false)
                return;
            UpdateController(controller => controller.Bounds = new Rectangle(0, 0, bounds.Right, bounds.Bottom));
            if (bounds.Right <= 0 || bounds.Bottom <= 0 || (_bottomCornerRadius <= 0 && _rightOcclusion <= 0 && _cornerMask.HasRegion == false && _holderCornerMask.HasRegion == false))
                return;

            var scale = TopLevel.GetTopLevel(this)?.RenderScaling
                ?? 1;

            var radius = (int)Math.Min(int.MaxValue, Math.Round(_bottomCornerRadius * scale));
            var clipped = (int)Math.Min(bounds.Right, Math.Ceiling(_rightOcclusion * scale));
            var masked = _cornerMask.Apply(_window, bounds.Right, bounds.Bottom, radius, clipped);
            var rootWindow = TopLevel.GetTopLevel(this)?.TryGetPlatformHandle();
            var holder = GetParent(_window);
            // Avalonia's attachment HWND must expose the same region as its browser child.
            // Never change the top-level or the shared offscreen parking window.
            if (rootWindow != null && holder != IntPtr.Zero && holder != rootWindow.Handle
                && GetParent(holder) == rootWindow.Handle)
            {
                masked = _holderCornerMask.Apply(holder, bounds.Right, bounds.Bottom, radius, clipped) && masked;
            }

            if (masked == false && _cornerMaskFailed == false)
                FailedEvt?.Invoke("The game viewport corner mask could not be updated.");
            _cornerMaskFailed = masked == false;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRectDto
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePaintDto
        {
            public IntPtr Context;
            public int Erase;
            public NativeRectDto Bounds;
            public int Restore;
            public int Incremental;
            public uint Reserved0;
            public uint Reserved1;
            public uint Reserved2;
            public uint Reserved3;
            public uint Reserved4;
            public uint Reserved5;
            public uint Reserved6;
            public uint Reserved7;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr BeginPaint(IntPtr window, out NativePaintDto paint);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EndPaint(IntPtr window, ref NativePaintDto paint);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateSolidBrush(uint colour);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr value);

        [DllImport("user32.dll")]
        private static extern int FillRect(IntPtr context, ref NativeRectDto bounds, IntPtr brush);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InvalidateRect(IntPtr window, IntPtr bounds, [MarshalAs(UnmanagedType.Bool)] bool erase);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr SubclassProcedure(IntPtr window, uint message, UIntPtr wp,
            IntPtr lp, UIntPtr subclassId, UIntPtr reference);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(uint extendedStyle, string className,
            string title, uint style, int x, int y, int width, int height, IntPtr parent,
            IntPtr menu, IntPtr instance, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyWindow(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetParent(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetClientRect(IntPtr window, out NativeRectDto rect);

        [DllImport("comctl32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowSubclass(IntPtr window, SubclassProcedure procedure,
            UIntPtr subclassId, UIntPtr reference);

        [DllImport("comctl32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RemoveWindowSubclass(IntPtr window, SubclassProcedure procedure,
            UIntPtr subclassId);

        [DllImport("comctl32.dll")]
        private static extern IntPtr DefSubclassProc(IntPtr window, uint message, UIntPtr wp, IntPtr lp);
    }
}
