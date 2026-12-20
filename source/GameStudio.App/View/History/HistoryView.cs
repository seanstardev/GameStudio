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
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Presents the current history branch and the available Undo and Redo actions.</summary>
    internal sealed class HistoryView : Grid
    {
        private readonly StackPanel _items = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        private readonly Button _undo = new() { Content = StudioIcons.Label("Undo", StudioIcons.Undo, 12, 4), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        private readonly Button _redo = new() { Content = StudioIcons.Label("Redo", StudioIcons.Redo, 12, 4), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        private readonly TextBlock _notice = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSalmon, FontSize = 11, IsVisible = false };
        private readonly Dictionary<string, Border> _cards = new(StringComparer.Ordinal);
        private readonly Dictionary<string, CardArrivalAnimation> _arrivals = new(StringComparer.Ordinal);
        private readonly CardArrivalTracker _pendingArrivals = new(StringComparer.Ordinal);
        private readonly DispatcherTimer _fill = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(16) };
        private readonly HashSet<string> _highlighted = new(StringComparer.Ordinal);
        private int _nextCard;
        private bool _attached;
        private bool _active = true;
        private IReadOnlyList<HistoryEntryDto> _rows = Array.Empty<HistoryEntryDto>();
        private readonly Dictionary<string, Button> _pins = new(StringComparer.Ordinal);
        private readonly HashSet<string> _expandedCards = new(StringComparer.Ordinal);
        private string? _selected;
        private bool _busy;
        private bool _activityActive;
        private bool _detailsLoading;
        private bool _vertical;

        private readonly Button _checkpoints = new() { Content = StudioIcons.Label("Checkpoints", StudioIcons.Checkpoint, 15, 5), HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly Border _checkpointDivider = new() { Height = 1, Background = StudioTheme.Brush("#334C65") };
        private StackPanel? _checkpointActions;
        private readonly StackPanel _commands = new() { Spacing = 8 };
        public event Func<Task>? CheckpointsRequestedEvt;
        public CardPageView Page { get; }
        public event Func<HistoryDirectionEnum, IReadOnlyList<string>, Task>? ChangeRequestedEvt;
        public event Func<string, Task<HistoryPreviewDto?>>? DetailsRequestedEvt;

        public HistoryView()
        {
            var controls = _commands;
            controls.Children.Add(_undo);
            controls.Children.Add(_redo);
            controls.Children.Add(_notice);
            var checkpointActions = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
            checkpointActions.Children.Add(_checkpointDivider);
            checkpointActions.Children.Add(_checkpoints);

            var commandArea = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), VerticalAlignment = VerticalAlignment.Stretch };
            commandArea.Children.Add(controls);
            Grid.SetRow(checkpointActions, 2);
            commandArea.Children.Add(checkpointActions);
            AutomationProperties.SetAutomationId(_checkpoints, "HistoryCheckpoints");

            _checkpoints.Click += async (_, _) =>
            {
                if (CheckpointsRequestedEvt != null)
                    await CheckpointsRequestedEvt();
            };

            _checkpointActions = checkpointActions;
            ActionButtonStyle.Regular(_checkpoints);
            ActionButtonStyle.Amber(_undo);
            ActionButtonStyle.Blue(_redo);
            ActionButtonStyle.Compact(_undo);
            ActionButtonStyle.Compact(_redo);
            AutomationProperties.SetAutomationId(_undo, "NativeHistoryUndo");
            AutomationProperties.SetAutomationId(_redo, "NativeHistoryRedo");
            AutomationProperties.SetName(_undo, "Undo");
            AutomationProperties.SetName(_redo, "Redo");
            _undo.Click += async (_, _) => await ChangeAsync(HistoryDirectionEnum.Undo);
            _redo.Click += async (_, _) => await ChangeAsync(HistoryDirectionEnum.Redo);
            Page = new CardPageView(commandArea, _items);

            Page.PropertyChanged += (_, args) =>
            {
                if (args.Property == Border.PaddingProperty)
                    commandArea.Margin = new Thickness(0, 0, 0, Math.Max(0, 8 - Page.Padding.Bottom));
            };

            _notice.PropertyChanged += (_, args) =>
            {
                if (args.Property == TextBlock.TextProperty)
                    _notice.IsVisible = string.IsNullOrEmpty(_notice.Text) == false;
            };

            commandArea.VerticalAlignment = VerticalAlignment.Stretch;
            base.Children.Add(Page);
            _fill.Tick += (_, _) => FillBatch();

            base.AttachedToVisualTree += (_, _) =>
            {
                _attached = true;
                UpdateLoading();
            };

            base.DetachedFromVisualTree += (_, _) =>
            {
                _attached = false;
                UpdateLoading();
            };

            RenderRows(new ProjectHistoryUpdateDto(Array.Empty<HistoryEntryDto>(), false, null));
        }

        public void SetActive(bool active)
        {
            _active = active;
            UpdateLoading();

            foreach (var pair in _arrivals)
            {
                pair.Value.SetActive(active);
                if (active && _pendingArrivals.Take(pair.Key))
                    pair.Value.Play();
            }
        }

        public void SetCheckpointAvailable(bool available)
        {
            _checkpoints.IsEnabled = available;
            ToolTip.SetShowOnDisabled(_checkpoints, true);
            ToolTip.SetTip(_checkpoints, available
                ? "Browse, play and create checkpoints."
                : "Open a game to browse its checkpoints.");
        }

        public void SetAdmission(bool activityActive, bool busy)
        {
            _activityActive = activityActive;
            _busy = busy;
            RefreshSelection();
        }

        public void ResetArrivals()
            => _pendingArrivals.Reset();

        public bool HasEntries
            => _rows.Count > 0;

        public void Present(ProjectHistoryUpdateDto update)
        {
            ArgumentNullException.ThrowIfNull(update);
            _pendingArrivals.Observe(update.Entries.Select(entry => entry.Name));
            RenderRows(update);
        }

        private void RenderRows(ProjectHistoryUpdateDto update)
        {
            _fill.Stop();
            _nextCard = 0;

            foreach (var arrival in _arrivals.Values)
                arrival.Dispose();
            _arrivals.Clear();

            var states = _rows.ToDictionary(entry => entry.Name, entry => entry.State, StringComparer.Ordinal);

            var changedStates = update.Entries.Where(entry => states.TryGetValue(entry.Name, out var state) && state != entry.State)
                .Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);

            _expandedCards.ExceptWith(changedStates);
            if (_selected != null && changedStates.Contains(_selected))
                _selected = null;

            _rows = Array.AsReadOnly(update.Entries.OrderBy(entry => IsRedo(entry)
                ? 0
                : 1).ThenByDescending(entry => entry.Sequence).ThenByDescending(entry => entry.CapturedAt)
                .ThenByDescending(entry => entry.Name, StringComparer.Ordinal).ToArray());

            _expandedCards.IntersectWith(_rows.Select(entry => entry.Name));
            if (_selected != null && _rows.All(row => row.Name != _selected))
                _selected = null;
            _cards.Clear();
            _pins.Clear();
            _items.Children.Clear();

            // Keep a stable scroll range and identity even before the expensive text and buttons exist.
            var extent = 0d;

            var initial = _vertical
                ? Math.Max(720, base.Bounds.Height) + 160
                : Math.Max(800, base.Bounds.Width) + 224;

            foreach (var entry in _rows)
            {
                var compact = (entry.Kind == "data" || IsRedo(entry)) && _expandedCards.Contains(entry.Name) == false;

                var width = compact
                    ? 44
                    : 224;

                var height = compact
                    ? 56
                    : 160;

                var slot = new Grid { Tag = entry.Name };
                if (_vertical)
                    slot.MinHeight = height;
                else
                    slot.Width = width;

                _items.Children.Add(slot);
                if (extent < initial)
                    BuildCard(_nextCard++);

                extent += _vertical
                    ? height + _items.Spacing
                    : width + _items.Spacing;
            }

            if (_rows.Count == 0)
                _items.Children.Add(StudioLayout.EmptyState("No history for this game."));
            RefreshSelection();
            SetActive(_active);
        }

        private void UpdateLoading()
        {
            if (_active && _attached && _cards.Count < _rows.Count)
                _fill.Start();
            else
                _fill.Stop();
        }

        /// <summary>Follow a scroll jump first, then continue even when the user never scrolls.</summary>
        private void FillBatch()
        {
            if (_active == false || _attached == false || _cards.Count == _rows.Count)
            {
                _fill.Stop();

                return;
            }

            var viewer = Page.CurrentViewer;

            var offset = _vertical
                ? viewer.Offset.Y
                : viewer.Offset.X;

            var length = _vertical
                ? viewer.Viewport.Height
                : viewer.Viewport.Width;

            if (length <= 0 || base.IsEffectivelyVisible == false)
                return;

            var first = FirstVisible(offset);
            var visible = first;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();

            // Avalonia controls must be created on the dispatcher. Yield between small groups.
            for (var count = 0; count < 3 && _cards.Count < _rows.Count; count++)
            {
                while (visible < _rows.Count && StartOf(visible) <= offset + length + 8 && _cards.ContainsKey(_rows[visible].Name))
                    visible++;

                if (visible < _rows.Count && StartOf(visible) <= offset + length + 8)
                {
                    LoadCard(visible++);
                }
                else
                {
                    while (_nextCard < _rows.Count && _cards.ContainsKey(_rows[_nextCard].Name))
                        _nextCard++;

                    if (_nextCard >= _rows.Count)
                        break;

                    if (_vertical && _nextCard < first)
                        Page.PreserveScrollAnchor();

                    LoadCard(_nextCard++);
                }

                if (System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 4)
                    break;
            }

            if (_cards.Count == _rows.Count)
                _fill.Stop();
        }

        private double StartOf(int index)
        {
            var bounds = _items.Children[index].Bounds;

            return _vertical
                ? bounds.Y
                : bounds.X;
        }

        private int FirstVisible(double offset)
        {
            var low = 0;
            var high = _rows.Count;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                var bounds = _items.Children[middle].Bounds;

                var end = _vertical
                    ? bounds.Bottom
                    : bounds.Right;

                if (end <= offset)
                    low = middle + 1;
                else
                    high = middle;
            }

            return low;
        }

        private void LoadCard(int index)
        {
            var entry = _rows[index];
            BuildCard(index);
            RefreshCard(entry);
            var arrival = _arrivals[entry.Name];
            arrival.SetActive(_active);

            if (_active && _pendingArrivals.Take(entry.Name))
                arrival.Play();
        }

        private void BuildCard(int index)
        {
            var entry = _rows[index];
            var redoEntry = IsRedo(entry);
            var content = new Grid { RowDefinitions = new RowDefinitions("Auto,1,*,1,16"), RowSpacing = 5, Margin = new Thickness(9) };
            var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 6, RowSpacing = 3 };
            var kindIcon = StudioIcons.Create(HistoryKindStyle.Icon(entry.Kind), Brushes.LightSteelBlue, 16);
            AutomationProperties.SetAutomationId(kindIcon, "HistoryKindIcon");
            AutomationProperties.SetName(kindIcon, HistoryKindStyle.Title(entry.Kind));
            var headingIcons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            headingIcons.Children.Add(entry.Agent == null
                ? kindIcon
                : new HistoryAgentLogoView(entry.Agent, kindIcon));
            if (redoEntry)
            {
                var redoIcon = StudioIcons.Create(StudioIcons.Redo, Brushes.LightSteelBlue, 16);
                AutomationProperties.SetAutomationId(redoIcon, "HistoryRedoIcon");
                headingIcons.Children.Add(redoIcon);
            }
            heading.Children.Add(headingIcons);

            var title = new StudioCaptionView
            {
                Text = HistoryKindStyle.Title(entry.Kind), FontWeight = FontWeight.SemiBold,
                Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center
            };

            Grid.SetColumn(title, 1);
            heading.Children.Add(title);

            var time = new TextBlock { Text = (entry.CreatedAt
                ?? entry.CapturedAt).ToLocalTime().ToString("g"), FontSize = 11, Foreground = Brushes.LightSteelBlue };

            AutomationProperties.SetAutomationId(time, "HistoryDateTime");
            Grid.SetRow(time, 1);
            Grid.SetColumnSpan(time, 3);
            heading.Children.Add(time);
            content.Children.Add(heading);
            AddDivider(1);
            var message = new ActivityMessageView(entry.Summary, Brushes.White) { FitRemainingHeight = _vertical == false };
            var details = CardDetailsButtonFactory.Create(message, "HistoryDetails-" + entry.Name, "View change details");
            details.Click += async (_, _) => await DetailsAsync(entry.Name);
            Grid.SetRow(details, 2);
            content.Children.Add(details);
            AddDivider(3);

            var state = new TextBlock { Text = entry.State + " · " + CountText.Format(entry.Operations.Count, "change", "changes"), FontSize = 11, Foreground = Brushes.LightSteelBlue };

            Grid.SetRow(state, 4);
            content.Children.Add(state);

            var pin = new Button
            {
                Content = StudioIcons.Create(StudioIcons.Pin, Brushes.LightSteelBlue, 14),
                Width = 24, Height = 24, Padding = new Thickness(4), CornerRadius = new CornerRadius(4),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top
            };

            AutomationProperties.SetName(pin, "Select history range through " + entry.Summary);
            AutomationProperties.SetAutomationId(pin, "HistoryPin-" + entry.Name);
            ToolTip.SetShowOnDisabled(pin, true);
            ToolTip.SetTip(pin, entry.State == HistoryStateEnum.Undone
                ? "Select Redo through this change"
                : "Unpin this change and the newer changes for Undo");

            pin.Click += (_, _) => TogglePin(entry);

            var pinSlot = new Border { Width = 24, Height = 24, IsHitTestVisible = false };
            Grid.SetColumn(pinSlot, 2);
            heading.Children.Add(pinSlot);

            var frame = new Border
            {
                Child = content, Width = _vertical
                    ? double.NaN
                    : 224, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1),
                Background = StudioTheme.Brush("#192B40"), BorderBrush = StudioTheme.Brush("#36526A")
            };

            frame.MinHeight = _vertical
                ? 160
                : 0;

            details.MaxHeight = _vertical
                ? 160
                : double.PositiveInfinity;

            _pins.Add(entry.Name, pin);
            _cards.Add(entry.Name, frame);
            var card = (Grid)_items.Children[index];
            card.Width = double.NaN;
            card.MinHeight = 0;
            card.Children.Add(frame);
            pin.Margin = new Thickness(10);
            card.Children.Add(pin);

            if (entry.Kind == "data" || redoEntry)
            {
                heading.ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto");
                Grid.SetColumn(pinSlot, 3);
                Grid.SetColumnSpan(time, 4);
                var collapse = SaveToggle(entry, false);
                var collapseSlot = new Border { Width = 24, Height = 24 };
                Grid.SetColumn(collapseSlot, 2);
                heading.Children.Add(collapseSlot);
                var expand = SaveToggle(entry, true);
                var compact = SavePreview(entry, new Border { Width = 24, Height = 24 });
                AutomationProperties.SetAutomationId(frame, (redoEntry
                    ? "HistoryRedoCard-"
                    : "HistorySaveCard-") + entry.Name);
                collapse.Click += (_, _) => SetExpanded(false, true);
                expand.Click += (_, _) => SetExpanded(true, true);
                SetExpanded(_expandedCards.Contains(entry.Name), false);

                void SetExpanded(bool expanded, bool focus)
                {
                    if (expanded)
                        _expandedCards.Add(entry.Name);
                    else
                        _expandedCards.Remove(entry.Name);

                    frame.Child = expanded
                        ? content
                        : compact;

                    frame.Width = _vertical
                        ? double.NaN
                        : expanded
                            ? 224
                            : 44;

                    frame.MinHeight = _vertical
                        ? expanded
                            ? 160
                            : 56
                        : 0;

                    pin.HorizontalAlignment = _vertical || expanded
                        ? HorizontalAlignment.Right
                        : HorizontalAlignment.Center;

                    card.Children.Remove(collapse);
                    card.Children.Remove(expand);

                    var toggle = expanded
                        ? collapse
                        : expand;

                    toggle.HorizontalAlignment = _vertical || expanded
                        ? HorizontalAlignment.Right
                        : HorizontalAlignment.Center;

                    toggle.VerticalAlignment = VerticalAlignment.Top;

                    toggle.Margin = _vertical || expanded
                        ? new Thickness(0, 10, 40, 0)
                        : new Thickness(0, 39, 0, 0);

                    card.Children.Add(toggle);
                    AutomationProperties.SetName(frame, HistoryKindStyle.Title(entry.Kind) + (expanded
                        ? ", expanded"
                        : ", collapsed"));
                    if (focus)
                    {
                        (expanded
                            ? collapse
                            : expand).Focus();
                        Page.Reveal(frame);
                    }
                }
            }

            _arrivals.Add(entry.Name, new CardArrivalAnimation(card));

            void AddDivider(int row)
            {
                var divider = new Border { Height = 1, Background = StudioTheme.Brush("#365069"), Margin = new Thickness(0, 2) };
                Grid.SetRow(divider, row);
                content.Children.Add(divider);
            }
        }

        public void SetVertical(bool vertical)
        {
            if (_vertical == vertical)
                return;
            Page.SetVertical(vertical);
            _vertical = vertical;
            if (_checkpointActions != null)
                Grid.SetRow(_checkpointActions, vertical
                    ? 1
                    : 2);

            _items.Orientation = vertical
                ? Orientation.Vertical
                : Orientation.Horizontal;

            RenderRows(new ProjectHistoryUpdateDto(_rows, false, null));
        }

        public void Reveal(string? name)
        {
            if (name != null && _cards.ContainsKey(name) == false)
            {
                for (var index = 0; index < _rows.Count; index++)
                {
                    if (_rows[index].Name != name)
                        continue;

                    // The slot already has bounds before the new card's first layout.
                    LoadCard(index);
                    Page.Reveal(_items.Children[index]);

                    return;
                }
            }

            if (name != null && _cards.TryGetValue(name, out var card))
                Page.Reveal(card);
            else if (_items.Children.Count > 0)
                Page.Reveal(_items.Children[0]);
        }

        private Button SaveToggle(HistoryEntryDto entry, bool expand)
        {
            var symbol = _vertical
                ? expand
                    ? StudioIcons.Chevron
                    : "M6 15 L12 9 L18 15"
                : expand
                    ? "M9 5 L16 12 L9 19"
                    : "M15 5 L8 12 L15 19";

            var caption = (expand
                ? "Expand "
                : "Collapse ") + HistoryKindStyle.Title(entry.Kind);

            var button = new Button
            {
                Content = StudioIcons.Create(symbol, Brushes.LightSteelBlue, 12), Width = 24, Height = 24,
                Padding = new Thickness(3), CornerRadius = new CornerRadius(4),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };

            AutomationProperties.SetAutomationId(button, (expand
                ? "HistoryExpand-"
                : "HistoryCollapse-") + entry.Name);
            AutomationProperties.SetName(button, caption);
            ToolTip.SetTip(button, caption);

            return button;
        }

        private Grid SavePreview(HistoryEntryDto entry, Control expand)
        {
            var preview = new Grid { Margin = new Thickness(9), RowSpacing = 5, ColumnSpacing = 6 };

            var icon = StudioIcons.Create(IsRedo(entry)
                ? StudioIcons.Redo
                : HistoryKindStyle.Icon(entry.Kind), Brushes.LightSteelBlue, 16);

            AutomationProperties.SetAutomationId(icon, "HistoryKindIcon");
            AutomationProperties.SetName(icon, HistoryKindStyle.Title(entry.Kind));

            var title = new TextBlock { Text = IsRedo(entry)
                ? "Redo #" + HistoryQuery.Range(_rows, HistoryDirectionEnum.Redo, entry.Name).Count + " · " + HistoryKindStyle.Title(entry.Kind)
                : HistoryKindStyle.Title(entry.Kind), FontWeight = FontWeight.SemiBold, Foreground = Brushes.LightSteelBlue };


            var date = new TextBlock { Text = (entry.CreatedAt
                ?? entry.CapturedAt).ToLocalTime().ToString("g"), FontSize = 11, Foreground = Brushes.LightSlateGray };

            AutomationProperties.SetAutomationId(date, "HistoryDateTime");

            preview.Children.Add(icon);
            preview.Children.Add(title);
            preview.Children.Add(date);
            preview.Children.Add(expand);
            if (_vertical)
            {
                preview.ColumnDefinitions = new ColumnDefinitions("Auto,*,24,24");
                preview.RowDefinitions = new RowDefinitions("Auto,Auto");
                preview.Children.Remove(icon);
                preview.Children.Remove(title);
                preview.Children.Remove(date);
                var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 6, RowSpacing = 5 };
                body.Children.Add(icon);
                Grid.SetRowSpan(icon, 2);
                Grid.SetColumn(title, 1);
                body.Children.Add(title);
                Grid.SetColumn(date, 1);
                Grid.SetRow(date, 1);
                body.Children.Add(date);
                var details = CardDetailsButtonFactory.Create(body, "HistoryCollapsedDetails-" + entry.Name, "View change details");
                details.Click += async (_, _) => await DetailsAsync(entry.Name);
                Grid.SetColumnSpan(details, 2);
                Grid.SetRowSpan(details, 2);
                preview.Children.Add(details);
                Grid.SetColumn(expand, 2);
                Grid.SetRowSpan(expand, 2);
                expand.VerticalAlignment = VerticalAlignment.Top;
            }
            else
            {
                preview.RowDefinitions = new RowDefinitions("24,24,Auto,*");
                Grid.SetRow(expand, 1);
                preview.Children.Remove(icon);
                preview.Children.Remove(title);

                var status = new CollapsedCardStatusView(IsRedo(entry)
                    ? StudioIcons.Redo
                    : HistoryKindStyle.Icon(entry.Kind), IsRedo(entry)
                        ? HistoryQuery.Range(_rows, HistoryDirectionEnum.Redo, entry.Name).Count.ToString()
                        : "Data", Brushes.LightSteelBlue);

                AutomationProperties.SetAutomationId(status, "HistoryCollapsedStatus-" + entry.Name);
                var details = CardDetailsButtonFactory.Create(status, "HistoryCollapsedDetails-" + entry.Name, "View change details");
                details.Click += async (_, _) => await DetailsAsync(entry.Name);
                Grid.SetRow(details, 2);
                Grid.SetRowSpan(details, 2);
                preview.Children.Add(details);
                date.IsVisible = false;
            }
            ToolTip.SetTip(preview, HistoryKindStyle.Title(entry.Kind) + " · " + date.Text + "\n" + entry.Summary
                + "\n" + entry.State + " · " + CountText.Format(entry.Operations.Count, "change", "changes"));

            return preview;
        }

        private static bool IsRedo(HistoryEntryDto entry)
            => entry.State is HistoryStateEnum.Undone or HistoryStateEnum.Redoing;

        private void TogglePin(HistoryEntryDto entry)
        {
            if (_busy || _activityActive)
                return;

            var direction = entry.State is HistoryStateEnum.Undone or HistoryStateEnum.Redoing
                ? HistoryDirectionEnum.Redo
                : HistoryDirectionEnum.Undo;

            if (HistoryQuery.Range(_rows, direction, entry.Name).Count == 0)
                return;

            var selected = _rows.FirstOrDefault(row => row.Name == _selected);
            var selectedRedo = selected?.State is HistoryStateEnum.Undone or HistoryStateEnum.Redoing;

            var current = selected != null && selectedRedo == (direction == HistoryDirectionEnum.Redo)
                ? Range(direction)
                : Array.Empty<string>();

            var index = current.ToList().IndexOf(entry.Name);
            if (index < 0)
                _selected = entry.Name;
            else
                _selected = index == 0
                    ? null
                    : current[index - 1];

            RefreshSelection();
        }

        private IReadOnlyList<string> Range(HistoryDirectionEnum direction)
        {
            var selected = _rows.FirstOrDefault(row => row.Name == _selected);
            var isRedo = selected?.State is HistoryStateEnum.Undone or HistoryStateEnum.Redoing;
            string? target;
            if (direction == HistoryDirectionEnum.Undo)
                target = isRedo == false
                    ? selected?.Name
                    : null;
            else
                target = isRedo
                    ? selected?.Name
                    : null;

            return target == null
                ? Array.Empty<string>()
                : HistoryQuery.Range(_rows, direction, target);
        }

        private void RefreshSelection()
        {
            var undo = Range(HistoryDirectionEnum.Undo);
            var redo = Range(HistoryDirectionEnum.Redo);
            var selected = _rows.FirstOrDefault(row => row.Name == _selected);

            _highlighted.Clear();
            if (selected != null)
            {
                _highlighted.UnionWith(selected.State is HistoryStateEnum.Undone or HistoryStateEnum.Redoing
                    ? redo
                    : undo);
            }

            foreach (var entry in _rows)
                if (_cards.ContainsKey(entry.Name))
                    RefreshCard(entry);

            _undo.IsEnabled = _busy == false && _activityActive == false && undo.Count > 0;
            _redo.IsEnabled = _busy == false && _activityActive == false && redo.Count > 0;
            ToolTip.SetTip(_undo, _activityActive
                ? "Finish or cancel this game's activities first."
                : (undo.Count == 0
                    ? "Unpin a change first."
                    : "Undo " + CountText.Format(undo.Count, "unpinned change", "unpinned changes")));

            var redoCaption = redo.Count == 0
                ? "Redo"
                : "Redo (" + redo.Count + ")";

            _redo.Content = StudioIcons.Label(redoCaption, StudioIcons.Redo, 12, 4);
            AutomationProperties.SetName(_redo, redoCaption);
            ToolTip.SetTip(_redo, _activityActive
                ? "Finish or cancel this game's activities first."
                : redo.Count == 0
                    ? "Pin a Redo change first."
                    : "Redo " + CountText.Format(redo.Count, "pinned change", "pinned changes"));
        }

        private void RefreshCard(HistoryEntryDto entry)
        {
            var frame = _cards[entry.Name];
            var redoEntry = IsRedo(entry);

            frame.Opacity = redoEntry
                ? 0.55
                : _highlighted.Contains(entry.Name)
                    ? 0.50
                    : 1;

            var reachable = entry.State != HistoryStateEnum.Undone
                || HistoryQuery.Range(_rows, HistoryDirectionEnum.Redo, entry.Name).Count > 0;

            var pin = _pins[entry.Name];
            if (pin.Content is Control graphic)
                graphic.IsVisible = (redoEntry
                    ? _highlighted.Contains(entry.Name)
                    : _highlighted.Contains(entry.Name) == false) && reachable;
            pin.IsEnabled = _busy == false && _activityActive == false && reachable;

            var repin = _highlighted.Contains(entry.Name) && reachable;

            pin.Background = StudioTheme.Brush(repin
                ? "#3C7998"
                : "#182437");

            pin.BorderBrush = StudioTheme.Brush(repin
                ? "#8ED7F0"
                : "#33465F");

            if (repin)
            {
                pin.Resources["ButtonBackgroundPointerOver"] = StudioTheme.Brush("#4C91B2");
                pin.Resources["ButtonBackgroundPressed"] = StudioTheme.Brush("#2C607C");
                pin.Resources["ButtonBorderBrushPointerOver"] = StudioTheme.Brush("#B8EBFF");
                pin.Resources["ButtonBorderBrushPressed"] = StudioTheme.Brush("#8ED7F0");
            }
            else
            {
                pin.Resources.Remove("ButtonBackgroundPointerOver");
                pin.Resources.Remove("ButtonBackgroundPressed");
                pin.Resources.Remove("ButtonBorderBrushPointerOver");
                pin.Resources.Remove("ButtonBorderBrushPressed");
            }

            var action = redoEntry
                ? _highlighted.Contains(entry.Name)
                    ? "Unpin this Redo and all later Redos"
                    : "Pin Redo through this change, including required earlier Redos"
                : _highlighted.Contains(entry.Name)
                    ? "Repin this change and shrink the selected range"
                    : "Unpin this change and extend the selected range";

            var pinTip = _activityActive
                ? "History pins cannot be changed while this game has an active activity. Finish or cancel its activities first."
                : _busy
                    ? "Wait for the current game operation to finish before changing history pins."
                    : reachable
                        ? action
                        : "This change is outside the current Redo sequence.";

            ToolTip.SetTip(pin, pinTip);
            AutomationProperties.SetName(pin, action + ": " + entry.Summary);

            frame.BorderBrush = StudioTheme.Brush(entry.Name == _selected
                ? "#79CFF0"
                : "#36526A");
        }

        private async Task ChangeAsync(HistoryDirectionEnum direction)
        {
            if (_busy || _activityActive || ChangeRequestedEvt == null)
                return;

            var range = Range(direction);
            if (range.Count == 0)
                return;

            _busy = true;
            _notice.Text = "";
            RefreshSelection();

            try
            {
                var summaries = range.Select(name => _rows.First(row => row.Name == name).Summary);
                if (await HistoryConfirmationView.ShowAsync(this, direction, range.Count, summaries) == false)
                    return;
                if (_activityActive)
                    return;

                await ChangeRequestedEvt(direction, range);
                _selected = null;
            }
            catch (Exception error)
            {
                _notice.Text = error.Message;
            }
            finally
            {
                _busy = false;
                RefreshSelection();
            }
        }

        private async Task DetailsAsync(string name)
        {
            if (_detailsLoading || DetailsRequestedEvt == null)
                return;

            _detailsLoading = true;

            try
            {
                using var overlay = ReadOnlyDetailsView.Begin(this, "Update details", "HistoryDetails");
                if (overlay == null)
                    return;

                await overlay.WaitForLoadingAsync();

                var detail = await DetailsRequestedEvt(name);
                if (detail != null && overlay.IsClosed == false)
                    await HistoryDetailsView.ShowAsync(this, detail, overlay);
            }
            catch (Exception error)
            {
                _notice.Text = error.Message;
            }
            finally
            {
                _detailsLoading = false;
            }
        }
    }
}
