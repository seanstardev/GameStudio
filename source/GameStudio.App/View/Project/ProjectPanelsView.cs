using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Docks the project panels and tracks which results and faults still need attention.</summary>
    internal sealed class ProjectPanelsView : Grid
    {
        private readonly ActivitiesView _activities;
        private readonly HistoryView _history;
        private readonly ResourcePageView _resource;
        private readonly StudioTabHeaderView _activityHeader;
        private readonly StudioTabHeaderView _historyHeader;
        private readonly StudioTabHeaderView _resourceHeader;
        private readonly Button _dock = new() { IsEnabled = false };
        private readonly BusyIndicatorView _activitySpinner = new();
        private int _activityCount;
        private bool _active;
        private bool _initial = true;
        private bool _collapsedByUser;
        private readonly Button _collapse = StudioIcons.RoundButton("M5 9 L12 16 L19 9", "Collapse panels");
        private bool _vertical;
        public bool IsCollapsed { get; private set; }
        public event Action? ExpansionChangedEvt;
        public event Action? DockRequestedEvt;
        private ProjectPanelEnum _selected;
        private bool _activityPending;
        private string? _activityTarget;
        private string? _attentionTarget;
        private bool _attentionFault;
        private bool _historyPending;
        private string? _recentHistory;
        private int _overlays;
        private bool _latestHistory;

        public ProjectPanelsView(ActivitiesView activities, HistoryView history)
            : this(activities, history, new ResourcePageView())
        {
        }

        public ProjectPanelsView(ActivitiesView activities, HistoryView history, ResourcePageView resource)
        {
            _activities = activities
                ?? throw new ArgumentNullException(nameof(activities));

            _history = history
                ?? throw new ArgumentNullException(nameof(history));

            _resource = resource
                ?? throw new ArgumentNullException(nameof(resource));

            base.RowDefinitions = new RowDefinitions("Auto,*");
            base.Margin = new Thickness(0, 0, 10, ComposerLayoutStyle.PromptMargin.Bottom);
            const double headingWidth = 110;
            var headings = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 4 };
            foreach (var column in headings.ColumnDefinitions)
                column.MaxWidth = headingWidth;

            _activityHeader = Header("Activity", ProjectPanelEnum.Activities, StudioIcons.Change, out var activityIcon);
            _historyHeader = Header("History", ProjectPanelEnum.History, StudioIcons.RecentPrompts, out var historyIcon);
            headings.Children.Add(_activityHeader);
            Grid.SetColumn(_historyHeader, 1);
            headings.Children.Add(_historyHeader);
            _resourceHeader = Header("Resources", ProjectPanelEnum.Resource, StudioIcons.ResourceTiles, out var resourceIcon);
            Grid.SetColumn(_resourceHeader, 2);
            headings.Children.Add(_resourceHeader);

            headings.SizeChanged += (_, args) =>
            {
                var showIcons = args.NewSize.Width >= headingWidth * 3 + headings.ColumnSpacing * 2;
                activityIcon.IsVisible = showIcons;
                historyIcon.IsVisible = showIcons;
                resourceIcon.IsVisible = showIcons;
            };

            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
            var baseline = new Border { Height = 1, Background = StudioTheme.Brush("#4AA5CE"), VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
            Grid.SetColumnSpan(baseline, 3);
            header.Children.Add(baseline);
            header.Children.Add(headings);
            _dock.Width = 26;
            _dock.Height = 26;
            _dock.MinWidth = 0;
            _dock.MinHeight = 0;
            _dock.Padding = new Thickness(0);
            _dock.CornerRadius = new CornerRadius(13);
            _dock.Clip = new EllipseGeometry(new Rect(0, 0, 26, 26));
            _dock.HorizontalContentAlignment = HorizontalAlignment.Center;
            _dock.VerticalContentAlignment = VerticalAlignment.Center;
            _dock.Margin = new Thickness(6, 0, 0, 0);
            _dock.VerticalAlignment = VerticalAlignment.Center;
            _dock.Cursor = new Cursor(StandardCursorType.Hand);
            _dock.Click += (_, _) => DockRequestedEvt?.Invoke();
            AutomationProperties.SetAutomationId(_dock, "ProjectPanelsDock");
            _collapse.Width = _collapse.Height = 26;
            _collapse.MinHeight = _collapse.MinWidth = 0;
            _collapse.Click += (_, _) => Collapse(true);
            AutomationProperties.SetAutomationId(_collapse, "ProjectPanelsCollapse");
            Grid.SetColumn(_collapse, 1);
            header.Children.Add(_collapse);
            Grid.SetColumn(_dock, 2);
            header.Children.Add(_dock);
            base.Children.Add(header);
            PaintDock(false);
            Grid.SetRow(activities, 1);
            Grid.SetRow(history, 1);
            base.Children.Add(activities);
            base.Children.Add(history);
            Grid.SetRow(resource, 1);
            base.Children.Add(resource);
            activities.AddHandler(InputElement.PointerPressedEvent, (_, _) => AcknowledgeFault(), RoutingStrategies.Tunnel, true);
            activities.AddHandler(InputElement.KeyDownEvent, (_, _) => AcknowledgeFault(), RoutingStrategies.Tunnel, true);
            base.AttachedToVisualTree += (_, _) => ReadOnlyDetailsView.VisibilityChangedEvt += OverlayChanged;

            base.DetachedFromVisualTree += (_, _) =>
            {
                ReadOnlyDetailsView.VisibilityChangedEvt -= OverlayChanged;
                _active = false;
                _activitySpinner.SetActive(false);
                _activities.SetActive(false);
                _history.SetActive(false);
                _resource.SetActive(false);
            };

            Select(ProjectPanelEnum.Activities, initial: true);
        }

        public void SetWorkspaceAvailable(bool available)
            => _dock.IsEnabled = available;

        public void SetVertical(bool vertical)
        {
            var inset = vertical
                ? 10
                : 0;

            base.Margin = new Thickness(inset, inset, 10, ComposerLayoutStyle.PromptMargin.Bottom);

            _activities.SetVertical(vertical);
            _history.SetVertical(vertical);
            _resource.SetVertical(vertical);
            _vertical = vertical;
            _collapse.IsVisible = !vertical && !IsCollapsed;
            if (vertical && IsCollapsed)
                Select(_selected);
            PaintDock(vertical);
        }

        private void PaintDock(bool vertical)
        {
            _dock.Content = StudioIcons.Create(vertical
                ? "M5 9 L12 16 L19 9"
                : "M5 15 L12 8 L19 15", Brushes.LightSteelBlue, 16);

            var caption = vertical
                ? "Return panels to bottom"
                : "Dock panels on the right";

            AutomationProperties.SetName(_dock, caption);
            ToolTip.SetTip(_dock, caption);
        }

        public void SetActive(bool active)
        {
            var activated = active && _active == false;
            _active = active;
            _activitySpinner.SetActive(active && _activityCount > 0);
            _activityHeader.SetActive(active);
            _historyHeader.SetActive(active);
            _resourceHeader.SetActive(active);
            _activities.SetActive(active && !IsCollapsed && _selected == ProjectPanelEnum.Activities);
            _history.SetActive(active && !IsCollapsed && _selected == ProjectPanelEnum.History);
            _resource.SetActive(active && !IsCollapsed && _selected == ProjectPanelEnum.Resource);
            if (activated)
            {
                if (IsCollapsed && !_collapsedByUser && _activityPending && !IsOverlayOpen())
                    Select(ProjectPanelEnum.Activities);
                else
                    Dispatcher.UIThread.Post(RevealPending, DispatcherPriority.Loaded);
            }
        }

        public void SetActivityCount(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            _activityCount = count;
            _activitySpinner.SetActive(_active && count > 0);
        }

        public void ActivityUpdated()
        {
            _initial = false;
            _latestHistory = false;
            _activityPending = true;
            if (_active && !_collapsedByUser && IsOverlayOpen() == false)
                Select(ProjectPanelEnum.Activities);
        }

        public void ShowSavedResource(ResourceBundleDto bundle)
        {
            ArgumentNullException.ThrowIfNull(bundle);
            _resource.ShowSaved(bundle);
            Select(ProjectPanelEnum.Resource);
        }

        public void ShowActivity(string activityId)
        {
            ArgumentException.ThrowIfNullOrEmpty(activityId);
            _activityTarget = activityId;
            _activityPending = true;
            _latestHistory = false;
            Select(ProjectPanelEnum.Activities);
        }

        public void ResultAvailable(string activityId)
            => NotifyResult(activityId, false);

        public void FaultAvailable(string activityId)
            => NotifyResult(activityId, true);

        public void SynchronizeAttention(IReadOnlyList<DiffActivityDto> activities)
        {
            ArgumentNullException.ThrowIfNull(activities);
            if (_attentionTarget == null)
                return;

            var item = activities.FirstOrDefault(item => item.DiffId == _attentionTarget);

            var pending = _attentionFault
                ? item?.Phase is "failed" or "rejected" or "blocked" or "resource-error"
                : item?.Phase == "ready";

            if (pending)
                return;

            if (_activityTarget == _attentionTarget)
            {
                _activityTarget = null;
                _activityPending = false;
            }
            AcknowledgeActivityAttention();
        }

        private void AcknowledgeFault()
        {
            if (_active && !IsCollapsed && _selected == ProjectPanelEnum.Activities && _attentionFault)
                AcknowledgeActivityAttention();
        }

        private void AcknowledgeActivityAttention()
        {
            _attentionTarget = null;
            _attentionFault = false;
            _activityHeader.SetAttention(false);
        }

        private void NotifyResult(string activityId, bool fault)
        {
            ArgumentException.ThrowIfNullOrEmpty(activityId);
            _latestHistory = false;
            _activityPending = true;
            _activityTarget = activityId;
            _attentionTarget = activityId;
            _attentionFault = fault;
            if (_active && !_collapsedByUser && IsOverlayOpen() == false)
                Select(ProjectPanelEnum.Activities);
            else
                Dispatcher.UIThread.Post(RevealPending, DispatcherPriority.Loaded);
        }

        public void HistoryUpdated(string? name)
        {
            _latestHistory = true;
            _historyPending = true;
            _recentHistory = name;
            if (_active && !_collapsedByUser && IsOverlayOpen() == false)
                Select(ProjectPanelEnum.History);
        }

        private StudioTabHeaderView Header(string title, ProjectPanelEnum page, string glyph, out Control icon)
        {
            var label = StudioIcons.Label(title, glyph, 16, 5);
            icon = label.Children[0];
            icon.IsVisible = false;
            AutomationProperties.SetAutomationId(icon, "PanelIcon-" + page);
            var caption = (StudioCaptionView)label.Children[1];
            caption.IsHeading = true;
            caption.FontSize = 12;
            caption.FontWeight = FontWeight.SemiBold;
            if (page == ProjectPanelEnum.Activities)
                label.Children.Insert(0, _activitySpinner);

            var button = StudioTabHeaderView.SelectButton(label);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Padding = new Thickness(3, 4);
            AutomationProperties.SetAutomationId(button, "ProjectPanel-" + page);

            button.Click += (_, _) =>
            {
                if (page == ProjectPanelEnum.Activities)
                    AcknowledgeActivityAttention();
                Select(page);
            };

            var body = new Grid();
            body.Children.Add(button);

            return new StudioTabHeaderView(body, page == ProjectPanelEnum.Activities);
        }

        public void ChooseInitialPanel(bool hasActivity)
        {
            if (!_initial)
                return;
            if (hasActivity)
            {
                Select(ProjectPanelEnum.Activities);
                return;
            }
            if (_history.HasEntries)
            {
                Select(ProjectPanelEnum.History);
                return;
            }

            _resource.CheckInitialScope(global =>
            {
                if (!_initial)
                    return;
                if (_history.HasEntries)
                    Select(ProjectPanelEnum.History);
                else if (global.HasValue)
                {
                    _resource.SelectScope(global.Value);
                    Select(ProjectPanelEnum.Resource);
                }
                else if (!_vertical)
                    Collapse(false);
            });
        }

        private void Collapse(bool user)
        {
            _initial = false;
            _collapsedByUser = user;
            IsCollapsed = true;
            _collapse.IsVisible = false;
            _activities.IsVisible = _history.IsVisible = _resource.IsVisible = false;
            _activities.SetActive(false);
            _history.SetActive(false);
            _resource.SetActive(false);
            ExpansionChangedEvt?.Invoke();
        }

        private void Select(ProjectPanelEnum page, bool initial = false)
        {
            _initial = initial;
            if (IsCollapsed)
            {
                IsCollapsed = false;
                _collapsedByUser = false;
                _collapse.IsVisible = !_vertical;
                ExpansionChangedEvt?.Invoke();
            }
            _selected = page;
            _history.IsVisible = page == ProjectPanelEnum.History;
            _activities.IsVisible = page == ProjectPanelEnum.Activities;
            _resource.IsVisible = page == ProjectPanelEnum.Resource;
            _historyHeader.SetSelected(page == ProjectPanelEnum.History);
            _activityHeader.SetSelected(page == ProjectPanelEnum.Activities);
            _resourceHeader.SetSelected(page == ProjectPanelEnum.Resource);
            _activities.SetActive(_active && page == ProjectPanelEnum.Activities);
            _history.SetActive(_active && page == ProjectPanelEnum.History);
            _resource.SetActive(_active && page == ProjectPanelEnum.Resource);
            Dispatcher.UIThread.Post(RevealPending, DispatcherPriority.Loaded);
        }

        private bool IsOverlayOpen()
            => _overlays > 0;

        private void RevealPending()
        {
            if (!_active || IsCollapsed || IsOverlayOpen())
                return;
            if (_selected == ProjectPanelEnum.History && _historyPending)
            {
                _history.Reveal(_recentHistory);
                _historyPending = false;
                _historyHeader.SetAttention(false);
            }
            else if (_selected == ProjectPanelEnum.Activities && _activityPending)
            {
                if (_activityTarget is { } target)
                    _activities.Reveal(target);
                else
                    _activities.RevealLatest();
                _activityTarget = null;
                _activityPending = false;
            }
        }

        private void OverlayChanged(Window owner, bool visible)
        {
            if (ReferenceEquals(TopLevel.GetTopLevel(this), owner) == false)
                return;

            _overlays = Math.Max(0, _overlays + (visible
                ? 1
                : -1));

            if (!visible && _overlays == 0 && _active && !_collapsedByUser)
            {
                if (_activityPending || _historyPending)
                    Select(_latestHistory
                        ? ProjectPanelEnum.History
                        : ProjectPanelEnum.Activities);
                else
                    Dispatcher.UIThread.Post(RevealPending, DispatcherPriority.Loaded);
            }
        }
    }
}
