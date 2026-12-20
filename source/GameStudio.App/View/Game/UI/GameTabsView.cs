using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameStudio.App
{
    /// <summary>Presents open games and routes tab selection and close requests.</summary>
    internal sealed class GameTabsView : Grid
    {
        internal const double ActionWidth = 130;

        private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
        private readonly ThinScrollView _scroll;
        private readonly Button _open;
        private readonly Button _create;
        private readonly GameTabDrag _drag;
        private readonly List<Button> _normalActions = new();
        private readonly List<MenuItem> _recoveryMenus = new();
        private readonly List<Control> _contextSurfaces = new();
        private readonly Dictionary<string, GamePreviewRecoveryView> _recoveries = new(StringComparer.Ordinal);
        private readonly List<Grid> _tabs = new();
        private readonly Dictionary<Grid, double> _labelWidths = new();
        private string _signature = "";
        private string _selected = "";
        private readonly List<Button> _selections = new();
        private readonly Dictionary<string, BusyIndicatorView> _loaders = new();
        private bool _selectionOnly;
        private bool _enabled;
        private bool _previewEnabled;
        private ProjectTabDto[] _presented = Array.Empty<ProjectTabDto>();
        private ProjectTabDto[]? _pendingTabs;
        private string? _pendingSelection;
        private Window? _ownerWindow;

        public Control Actions { get; }

        public event Func<string, string, Task>? ActionRequestedEvt;
        public event Action<string, string?>? ReorderRequestedEvt;

        public GameTabsView()
        {
            base.RowDefinitions = new RowDefinitions("Auto");
            base.Margin = new Thickness(0, 8, 10, 0);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
            _open = new Button { Content = StudioIcons.Label("Open game", StudioIcons.OpenFolder), Width = ActionWidth };
            _create = new Button { Content = StudioIcons.Label("New game", StudioIcons.CreateGame), Width = ActionWidth };
            ActionButtonStyle.Regular(_open);
            ActionButtonStyle.Regular(_create);
            AutomationProperties.SetAutomationId(_open, "NativeOpenGame");
            AutomationProperties.SetAutomationId(_create, "NativeNewGame");
            actions.Children.Add(_create);
            actions.Children.Add(_open);
            _open.Click += async (_, _) => await RequestAsync("open", "");
            _create.Click += async (_, _) => await RequestAsync("new", "");
            Actions = actions;

            var strip = new StudioTabStripView(_strip);
            _scroll = strip.Scroller;

            _drag = new GameTabDrag(this, _strip, _scroll);

            _scroll.Viewer.SizeChanged += (_, _) =>
            {
                ResizeTabs();

                if (_drag.IsTracking == false)
                    Dispatcher.UIThread.Post(RevealSelected, DispatcherPriority.Loaded);
            };

            _scroll.Viewer.PropertyChanged += (_, args) =>
            {
                if (args.Property == ScrollViewer.OffsetProperty || args.Property == ScrollViewer.ViewportProperty)
                    UpdateAnimationActivity();
            };

            base.Children.Add(strip);
            base.Children.Add(_drag.Overlay);

            _drag.FinishedEvt += ApplyDeferredPresentation;

            _drag.MoveRequestedEvt += (id, before) =>
            {
                if (_enabled)
                    ReorderRequestedEvt?.Invoke(id, before);
            };

            SetEnabled(false);

            base.PropertyChanged += (_, args) =>
            {
                if (args.Property == IsVisibleProperty)
                    UpdateAnimationActivity();
            };

            base.AttachedToVisualTree += (_, _) =>
            {
                _ownerWindow = TopLevel.GetTopLevel(this) as Window;
                if (_ownerWindow != null)
                    _ownerWindow.PropertyChanged += OnOwnerChanged;
                UpdateAnimationActivity();
            };

            base.DetachedFromVisualTree += (_, _) =>
            {
                _pendingTabs = null;
                _drag.Cancel(false);
                if (_ownerWindow != null)
                    _ownerWindow.PropertyChanged -= OnOwnerChanged;
                _ownerWindow = null;
                foreach (var recovery in _recoveries.Values)
                    recovery.SetActive(false);
            };
        }

        public void SetEnabled(bool enabled)
        {
            SetAvailability(enabled, enabled);
        }

        public void SetAvailability(bool enabled, bool previewEnabled)
            => SetTabAvailability(enabled, previewEnabled, false);

        // Only completed tabs can be selected while the saved tab order is being restored.
        public void SetTabAvailability(bool enabled, bool previewEnabled, bool selectionOnly)
        {
            if (_selectionOnly != selectionOnly)
                _signature = "";
            _selectionOnly = selectionOnly;
            _enabled = enabled;
            _previewEnabled = previewEnabled;
            var editable = enabled && selectionOnly == false;

            _open.IsEnabled = editable;
            _create.IsEnabled = editable;
            if (editable == false)
                _drag.Cancel();
            foreach (var button in _normalActions)
                button.IsEnabled = editable;
            foreach (var button in _selections)
                button.IsEnabled = enabled;
            foreach (var surface in _contextSurfaces)
                surface.IsVisible = enabled == false && previewEnabled;
            foreach (var tab in _presented)
            {
                if (_recoveries.TryGetValue(tab.Id, out var recovery))
                    recovery.Present(tab.Recovery, previewEnabled && tab.HasPreview, tab.RecoveryStatus);
            }

            foreach (var item in _recoveryMenus)
            {
                var tab = _presented.Single(row => row.Id == (string)item.Tag!);

                item.IsEnabled = previewEnabled && tab.Recovery != GamePreviewRecoveryEnum.Stopping
                    && (AutomationProperties.GetAutomationId(item)?.StartsWith("StopPreview-", StringComparison.Ordinal) != true
                        || tab.Recovery != GamePreviewRecoveryEnum.Stopped);
            }
            UpdateAnimationActivity();
        }

        public void Present(string selectedId, IReadOnlyList<ProjectTabDto> tabs)
        {
            ArgumentNullException.ThrowIfNull(selectedId);
            ArgumentNullException.ThrowIfNull(tabs);
            if (tabs.Any(tab => tab == null))
                throw new ArgumentException(
                    "Game tabs must not contain null entries.", nameof(tabs));
            if (tabs.Select(tab => tab.Id).Distinct(StringComparer.Ordinal).Count() != tabs.Count)
                throw new ArgumentException(
                    "Game tab identities must be unique.", nameof(tabs));

            if (_drag.IsTracking && _presented.Select(tab => tab.Id).SequenceEqual(tabs.Select(tab => tab.Id)))
            {
                _pendingTabs = tabs.ToArray();
                _pendingSelection = selectedId;

                return;
            }
            _pendingTabs = null;
            _drag.Cancel(false);
            var signature = System.Text.Json.JsonSerializer.Serialize(new { selectedId, tabs });
            if (_signature == signature)
                return;

            _signature = signature;
            var revealSelection = _selected != selectedId || _presented.Length == 0;
            _selected = selectedId;
            _presented = tabs.ToArray();
            foreach (var header in _strip.Children.OfType<StudioTabHeaderView>())
                header.ContextMenu?.Close();
            _strip.Children.Clear();
            _tabs.Clear();
            _labelWidths.Clear();
            _normalActions.Clear();
            _selections.Clear();
            _loaders.Clear();
            _recoveryMenus.Clear();
            _contextSurfaces.Clear();
            _recoveries.Clear();
            foreach (var tab in tabs)
            {
                var selected = tab.Id == selectedId;

                var title = new StudioCaptionView
                {
                    Text = tab.Name, IsHeading = true,
                    FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                    FontWeight = selected
                        ? FontWeight.SemiBold
                        : FontWeight.Normal
                };

                var caption = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 6 };
                if (tab.Loading)
                {
                    AddLoadingTab(tab, title);
                    continue;
                }

                var waiting = new BusyIndicatorView();
                waiting.SetActive(tab.Busy);
                caption.Children.Add(waiting);
                Grid.SetColumn(title, 1);
                caption.Children.Add(title);
                if (tab.Unread)
                {
                    var unread = tab.Fault
                        ? StudioAttentionStyle.FaultBadge()
                        : StudioAttentionStyle.NewBadge();

                    Grid.SetColumn(unread, 2);
                    caption.Children.Add(unread);
                }

                var select = StudioTabHeaderView.SelectButton(caption);
                select.MinWidth = 0;
                select.ClipToBounds = true;
                ToolTip.SetTip(select, tab.Name);
                AutomationProperties.SetName(select, tab.Name + (selected
                    ? ", selected"
                    : "") + (tab.Fault
                        ? ", Fault"
                        : tab.Unread
                            ? ", NEW"
                            : ""));
                AutomationProperties.SetAutomationId(select, "GameTab-" + tab.Id);
                var recovery = new GamePreviewRecoveryView(tab.Id);
                recovery.Present(tab.Recovery, _previewEnabled && tab.HasPreview, tab.RecoveryStatus);
                _recoveries.Add(tab.Id, recovery);
                var cog = StudioTabHeaderView.ActionButton(StudioIcons.Gear, "Game settings", "GameSettings-" + tab.Id);
                var close = StudioTabHeaderView.ActionButton(StudioIcons.Clear, "Close game", "CloseGame-" + tab.Id);
                var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), UseLayoutRounding = false, Tag = tab.Id };
                body.Children.Add(select);
                Grid.SetColumn(recovery, 1);
                body.Children.Add(recovery);
                Grid.SetColumn(cog, 2);
                body.Children.Add(cog);
                Grid.SetColumn(close, 3);
                body.Children.Add(close);

                var frame = new StudioTabHeaderView(body, selected);
                frame.Tag = tab.Id;
                frame.SetActive(base.IsEffectivelyVisible);
                frame.SetAttention(tab.Unread, tab.Fault);

                if (tab.HasPreview)
                {
                    frame.ContextMenu = RecoveryMenu(tab);
                    // Keep a right-click target over a disabled title during posting.
                    var contextSurface = new Border { Background = Brushes.Transparent, IsVisible = false };
                    body.Children.Add(contextSurface);
                    _contextSurfaces.Add(contextSurface);
                }

                if (_selectionOnly == false)
                    _drag.Attach(select, frame, tab.Id);

                select.Click += async (_, _) =>
                {
                    if (_drag.SuppressClick(tab.Id) == false)
                        await RequestAsync("select", tab.Id);
                };

                recovery.Action.Click += async (_, _) => await RequestAsync(tab.Recovery is GamePreviewRecoveryEnum.Failed or GamePreviewRecoveryEnum.Stopped
                    ? "retry-preview"
                    : "stop-preview", tab.Id);

                cog.Click += async (_, _) => await RequestAsync("settings", tab.Id);
                close.Click += async (_, _) => await RequestAsync("close", tab.Id);
                _selections.Add(select);
                _normalActions.AddRange(new[] { cog, close });
                title.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                _labelWidths.Add(body, title.DesiredSize.Width + (tab.Busy
                    ? 20
                    : 0) + (tab.Unread
                        ? tab.Fault
                            ? 40
                            : 32
                        : 0));
                _tabs.Add(body);
                _strip.Children.Add(frame);
            }
            SetTabAvailability(_enabled, _previewEnabled, _selectionOnly);
            ResizeTabs();

            if (revealSelection)
                Dispatcher.UIThread.Post(RevealSelected, DispatcherPriority.Loaded);
        }

        // Loading is a trailing themed spinner. Agent activity retains the leading cyan arc.
        private void AddLoadingTab(ProjectTabDto tab, StudioCaptionView title)
        {
            var spinner = new BusyIndicatorView(StudioTheme.Brush("#60A5FA"), 16);
            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, Tag = tab.Id };

            title.Opacity = 0.65;
            title.Margin = new Thickness(10, 0, 0, 0);
            spinner.Margin = new Thickness(0, 0, 9, 0);
            Grid.SetColumn(spinner, 1);
            body.Children.Add(title);
            body.Children.Add(spinner);
            var frame = new StudioTabHeaderView(body, false) { Tag = tab.Id, IsEnabled = false };

            AutomationProperties.SetAutomationId(frame, "LoadingGame-" + tab.Name);
            AutomationProperties.SetName(frame, "Loading " + tab.Name);
            _loaders.Add(tab.Id, spinner);
            _tabs.Add(body);
            _strip.Children.Add(frame);
            frame.SizeChanged += (_, _) => UpdateAnimationActivity();
        }

        private void ResizeTabs()
        {
            var width = Math.Clamp(Math.Floor((_scroll.Viewer.Bounds.Width - Math.Max(0, _tabs.Count - 1) * 4 - 2) / Math.Max(1, _tabs.Count)), 84, 210);
            foreach (var body in _tabs)
            {
                ((Border)body.Parent!).Width = width;

                if (body.Tag is string id && _loaders.ContainsKey(id))
                    continue;

                var recoveryWidth = body.Children[1].IsVisible
                    ? 28
                    : 0;

                body.Children[2].IsVisible = width >= Math.Max(156, _labelWidths[body] + 78 + recoveryWidth);
                body.Children[3].IsVisible = width >= 108 + recoveryWidth;
            }
            UpdateAnimationActivity();
        }

        private void RevealSelected()
        {
            var selected = _tabs.FirstOrDefault(tab => Equals(tab.Tag, _selected));
            if (selected?.Parent is Control frame)
                frame.BringIntoView();
        }

        private async Task RequestAsync(string action, string id)
        {
            var permitted = action is "stop-preview" or "retry-preview"
                ? _previewEnabled
                : _enabled;

            if (permitted && ActionRequestedEvt != null)
                await ActionRequestedEvt(action, id);
        }

        private ContextMenu RecoveryMenu(ProjectTabDto tab)
        {
            var stop = new MenuItem
            {
                Header = "Stop preview", Icon = StudioIcons.Create(StudioIcons.Stop, Brushes.LightSteelBlue, 15), Tag = tab.Id
            };

            var retry = new MenuItem
            {
                Header = "Retry preview", Icon = StudioIcons.Create(StudioIcons.Refresh, Brushes.LightSteelBlue, 15), Tag = tab.Id,
                IsVisible = tab.Recovery is GamePreviewRecoveryEnum.Failed or GamePreviewRecoveryEnum.Stopped
            };

            AutomationProperties.SetAutomationId(stop, "StopPreview-" + tab.Id);
            AutomationProperties.SetAutomationId(retry, "RetryPreview-" + tab.Id);
            stop.Click += async (_, _) => await RequestAsync("stop-preview", tab.Id);
            retry.Click += async (_, _) => await RequestAsync("retry-preview", tab.Id);
            _recoveryMenus.Add(stop);
            _recoveryMenus.Add(retry);

            return new ContextMenu { ItemsSource = new[] { stop, retry } };
        }

        private void ApplyDeferredPresentation()
        {
            var pending = _pendingTabs;
            var selected = _pendingSelection;
            _pendingTabs = null;
            _pendingSelection = null;
            if (pending != null && selected != null)
                Present(selected, pending);
        }

        private void OnOwnerChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.Property == Window.WindowStateProperty || args.Property == IsVisibleProperty)
                UpdateAnimationActivity();
        }

        private void UpdateAnimationActivity()
        {
            var active = base.IsEffectivelyVisible && _ownerWindow?.WindowState != WindowState.Minimized;
            foreach (var header in _strip.Children.OfType<StudioTabHeaderView>())
            {
                var point = header.TranslatePoint(default, this);
                var visible = active && point != null && new Rect(point.Value, header.Bounds.Size).Intersects(new Rect(base.Bounds.Size));
                header.SetActive(visible);
                if (header.Tag is string key && _loaders.TryGetValue(key, out var spinner))
                    spinner.SetActive(visible);
                if (header.Tag is string id && _recoveries.TryGetValue(id, out var recovery))
                    recovery.SetActive(visible && _previewEnabled);
            }
        }
    }
}
