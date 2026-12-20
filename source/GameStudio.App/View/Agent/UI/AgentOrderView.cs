using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace GameStudio.App
{
    /// <summary>Previews a reorder locally and updates the agent catalogue only after a valid drop.</summary>
    internal sealed class AgentOrderView : Grid, IDisposable
    {
        // View preference only: survives reopening settings, never serialized to catalog/settings files.
        private static bool _showDisabledInSession;
        private bool _stackedOptions;
        private Control? _trailingAction;

        private readonly Grid _options = new()
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), RowDefinitions = new RowDefinitions("Auto"),
            ColumnSpacing = 16, RowSpacing = 4
        };

        private readonly StudioCheckBoxUI _showDisabled = new()
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = new StudioCaptionView { Text = "Show disabled agents", SharedBaseline = true, FontSize = 11 }
        };

        private readonly WrapPanel _buttons = new() { Orientation = Orientation.Horizontal, ItemSpacing = 6, ItemsAlignment = WrapPanelItemsAlignment.Center };
        private readonly ThinScrollView _scroller;
        private readonly Canvas _overlay = new() { IsHitTestVisible = false };
        private readonly Border _marker = new() { Width = 3, Background = StudioTheme.Brush("#00BFFF"), IsVisible = false };
        private readonly StudioCaptionView _hint = new() { Text = "Click an agent to edit; drag its handle to reorder. Save to keep changes.", SharedBaseline = true, FontSize = 11, Foreground = Brushes.LightSteelBlue, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        private AgentDefinitionDto[] _agents = Array.Empty<AgentDefinitionDto>();
        private Button? _dragButton;
        private Button? _dragHandle;
        private IPointer? _pointer;
        private Point _start;
        private Point _grabOffset;
        private Point _dragViewportPoint;
        private readonly Image _dragImage = new() { IsVisible = false };
        private RenderTargetBitmap? _dragBitmap;
        private bool _dragged;
        private int _target = -1;
        private bool _samePosition;
        private string? _dropId;
        private readonly DispatcherTimer _popTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
        private readonly Stopwatch _popClock = new();
        private Control? _popTarget;
        private ScaleTransform? _popScale;
        private double _popFrom;
        private double _popPeak;
        private readonly Dictionary<string, ProviderFaviconView> _icons = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _iconKeys = new(StringComparer.Ordinal);
        private readonly CancellationTokenSource _lifetime = new();

        private readonly HttpClient _iconClient = new(new HttpClientHandler
        {
            UseCookies = false, MaxConnectionsPerServer = 2,
            AutomaticDecompression = DecompressionMethods.All
        }) { Timeout = TimeSpan.FromSeconds(6) };

        private bool _disposed;
        private string _selectedId = "";
        private readonly HashSet<string> _disabledIds = new(StringComparer.Ordinal);
        private readonly HashSet<string> _sleepingIds = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SleepIndicatorView> _sleepIndicators = new(StringComparer.Ordinal);
        private bool _presentationActive;

        public event Action<string, int>? MoveRequestedEvt;
        public event Action<string>? SelectedEvt;

        public bool ShowDisabledAgents
            => _showDisabled.IsChecked == true;

        public AgentOrderView()
        {
            _popTimer.Tick += (_, _) => AnimatePop();
            base.RowDefinitions = new RowDefinitions("Auto,Auto");
            base.RowSpacing = 5;
            var viewport = new Grid();
            viewport.Children.Add(_buttons);
            _overlay.Children.Add(_marker);
            _overlay.Children.Add(_dragImage);
            viewport.Children.Add(_overlay);
            _scroller = new ThinScrollView(viewport, Orientation.Vertical);
            base.Children.Add(_scroller);
            _scroller.Viewer.ScrollChanged += (_, _) => PositionDrag();
            _showDisabled.IsChecked = _showDisabledInSession;
            AutomationProperties.SetAutomationId(_showDisabled, "AgentSettingsShowDisabled");
            AutomationProperties.SetName(_showDisabled, "Show disabled agents");
            _options.Children.Add(_showDisabled);
            Grid.SetColumn(_hint, 1);
            _options.Children.Add(_hint);
            _hint.Bind(ToolTip.TipProperty, _hint.GetObservable(TextBlock.TextProperty));
            _hint.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetRow(_options, 1);
            base.Children.Add(_options);
            base.SizeChanged += (_, _) => LayoutOptions();

            _showDisabled.IsCheckedChanged += (_, _) =>
            {
                _showDisabledInSession = _showDisabled.IsChecked == true;
                CancelDrag();
                SetSelected(_selectedId);
            };

            AutomationProperties.SetAutomationId(this, "AgentOrderPreview");
            base.DetachedFromVisualTree += (_, _) => Dispose();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var rowHeight = 0d;
            foreach (var button in _buttons.Children.Where(button => button.IsVisible))
            {
                button.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, button.DesiredSize.Height);
            }
            // Each button already owns the six-DIP gap below its row.
            _scroller.MaxHeight = rowHeight * 4;

            return base.MeasureOverride(availableSize);
        }

        public void SetTrailingAction(Control action)
        {
            ArgumentNullException.ThrowIfNull(action);
            if (_trailingAction != null)
                _options.Children.Remove(_trailingAction);
            _trailingAction = action;
            action.HorizontalAlignment = HorizontalAlignment.Right;
            action.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(action, 2);
            _options.Children.Add(action);
            if (TopLevel.GetTopLevel(this) != null)
                LayoutOptions();
        }

        private void LayoutOptions()
        {
            // Star columns may have constrained the previous measurement to zero.
            // Choose the layout from the checkbox's intrinsic label width instead.
            _showDisabled.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _trailingAction?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            var sideWidth = Math.Max(_showDisabled.DesiredSize.Width, _trailingAction?.DesiredSize.Width
                ?? 0);

            var middleWidth = Math.Max(0, base.Bounds.Width - 2 * (sideWidth + _options.ColumnSpacing));
            var stacked = middleWidth < 300;
            if (stacked != _stackedOptions)
            {
                _stackedOptions = stacked;

                _options.RowDefinitions = new RowDefinitions(stacked
                    ? "Auto,Auto"
                    : "Auto");

                Grid.SetColumn(_hint, stacked
                    ? 0
                    : 1);

                Grid.SetColumnSpan(_hint, stacked
                    ? 3
                    : 1);

                Grid.SetRow(_hint, stacked
                    ? 1
                    : 0);
            }

            _hint.TextWrapping = stacked
                ? TextWrapping.Wrap
                : TextWrapping.NoWrap;

            _hint.MaxWidth = stacked
                ? base.Bounds.Width
                : middleWidth;
        }

        public void SetAgents(IReadOnlyList<AgentDefinitionDto> agents)
        {
            ArgumentNullException.ThrowIfNull(agents);
            ObjectDisposedException.ThrowIf(_disposed, this);
            CancelDrag();
            foreach (var icon in _icons.Values)
                if (icon.Parent is Panel parent)
                    parent.Children.Remove(icon);
            _agents = agents.ToArray();
            _disabledIds.Clear();
            foreach (var agent in _agents.Where(agent => agent.Disabled))
                _disabledIds.Add(agent.Id);
            foreach (var id in _icons.Keys.Where(id => _agents.All(agent => agent.Id != id)).ToArray())
            {
                _icons[id].Dispose();
                _icons.Remove(id);
                _iconKeys.Remove(id);
            }
            foreach (var indicator in _sleepIndicators.Values)
                indicator.SetActive(false);
            _sleepIndicators.Clear();
            _buttons.Children.Clear();
            foreach (var agent in _agents)
            {
                var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
                label.Children.Add(IconFor(agent));
                label.Children.Add(new StudioCaptionView { Text = agent.Name, VerticalAlignment = VerticalAlignment.Center });
                label.Children.Add(new AgentResourceMarkerView(agent));

                var sleep = new SleepIndicatorView { VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetAutomationId(sleep, "OrderAgentSleep-" + agent.Id);
                _sleepIndicators.Add(agent.Id, sleep);
                label.Children.Add(sleep);

                var handle = new Button
                {
                    Content = StudioIcons.Create("M8 5 H9 M15 5 H16 M8 12 H9 M15 12 H16 M8 19 H9 M15 19 H16", Brushes.LightSteelBlue, 16),
                    Width = 20, Height = 20, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
                    Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                    BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(3),
                    VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.SizeAll)
                };

                AutomationProperties.SetAutomationId(handle, "DragAgent-" + agent.Id);
                AutomationProperties.SetName(handle, "Drag to reorder " + agent.Name);
                ToolTip.SetTip(handle, "Drag to reorder " + agent.Name);
                handle.Click += (_, args) => args.Handled = true;
                handle.AddHandler(InputElement.PointerPressedEvent, BeginDrag, RoutingStrategies.Tunnel);
                handle.PointerMoved += MoveDrag;
                handle.AddHandler(InputElement.PointerReleasedEvent, EndDrag, RoutingStrategies.Tunnel);
                handle.PointerCaptureLost += (_, _) => CancelDrag();
                label.Children.Add(handle);

                var button = new Button
                {
                    Content = label, Tag = agent.Id, Padding = new Thickness(12, 7), FontSize = 12,
                    Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(9),
                    Background = StudioTheme.Brush("#121E2E"),
                    BorderBrush = StudioTheme.Brush("#2A3B51"), BorderThickness = new Thickness(1),
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                    RenderTransform = new ScaleTransform(1, 1), Transitions = new Avalonia.Animation.Transitions(),
                    Cursor = new Cursor(StandardCursorType.Hand)
                };

                button.Template = new FuncControlTemplate<Button>((control, _) =>
                {
                    var surface = new Border
                    {
                        BorderThickness = control.BorderThickness, CornerRadius = control.CornerRadius,
                        Padding = control.Padding,
                        Child = new ContentPresenter { Content = control.Content, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center }
                    };

                    surface.Bind(Border.BackgroundProperty, control.GetObservable(Button.BackgroundProperty));
                    surface.Bind(Border.BorderBrushProperty, control.GetObservable(Button.BorderBrushProperty));

                    return surface;
                });

                AutomationProperties.SetAutomationId(button, "OrderAgent-" + agent.Id);
                AutomationProperties.SetName(button, "Edit " + agent.Name);
                var reason = agent.DisabledReason.Trim();
                if (reason.Length > 140)
                    reason = reason[..137] + "...";
                ToolTip.SetTip(button, agent.Disabled
                    ? "Disabled" + (reason.Length == 0
                        ? ""
                        : " · " + reason) + "\nEdit " + agent.Name
                    : "Edit " + agent.Name);

                button.Click += (_, args) =>
                {
                    args.Handled = true;
                    SelectedEvt?.Invoke(agent.Id);
                };

                _buttons.Children.Add(button);
            }
            SetSelected(_selectedId);
            if (_dropId != null && _buttons.Children.OfType<Button>().FirstOrDefault(button => Equals(button.Tag, _dropId)) is { } dropped)
            {
                _dropId = null;
                Pop(dropped, false);
            }
        }

        public void SetSleepingAgents(IReadOnlyCollection<string> ids, bool visible)
        {
            ArgumentNullException.ThrowIfNull(ids);
            if (_disposed)
                return;
            _sleepingIds.Clear();
            _sleepingIds.UnionWith(ids);
            _presentationActive = visible;
            UpdateSleep();
        }

        private void UpdateSleep()
        {
            foreach (var pair in _sleepIndicators)
                pair.Value.SetActive(_disposed == false && _presentationActive
                    && _disabledIds.Contains(pair.Key) == false && _sleepingIds.Contains(pair.Key));
        }

        public void ShowResourcePreference(bool preferred)
        {
            var button = _buttons.Children.OfType<Button>().FirstOrDefault(item => Equals(item.Tag, _selectedId));
            if (button?.Content is StackPanel label)
                label.Children.OfType<AgentResourceMarkerView>().Single().IsVisible = preferred;
        }

        public void SetSelected(string? id)
        {
            var previous = _selectedId;

            _selectedId = id
                ?? "";

            var changed = previous != _selectedId;

            foreach (var button in _buttons.Children.OfType<Button>())
            {
                var selected = Equals(button.Tag, _selectedId);
                var disabled = _disabledIds.Contains((string)button.Tag!);
                button.IsVisible = disabled == false || _showDisabled.IsChecked == true;

                button.Opacity = disabled
                    ? 0.45
                    : 1;

                button.Background = StudioTheme.Brush(disabled
                    ? "#252B34"
                    : selected
                    ? "#183E60"
                    : "#121E2E");

                button.BorderBrush = StudioTheme.Brush(selected
                    ? "#4A96CB"
                    : "#2A3B51");
            }
            UpdateSleep();
            if (changed)
                Dispatcher.UIThread.Post(() =>
                {
                    if (_disposed == false)
                        _buttons.Children.OfType<Button>().FirstOrDefault(button => button.IsVisible && Equals(button.Tag, _selectedId))?.BringIntoView();
                }, DispatcherPriority.Loaded);
        }

        public void SetDisabled(string id, bool disabled)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            if (disabled)
                _disabledIds.Add(id);
            else
                _disabledIds.Remove(id);

            SetSelected(_selectedId);
        }

        public Control CreateIcon(AgentDefinitionDto agent)
        {
            ArgumentNullException.ThrowIfNull(agent);
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (Uri.TryCreate(agent.Url, UriKind.Absolute, out var provider) == false || provider.Scheme != Uri.UriSchemeHttps || provider.UserInfo.Length != 0
                || agent.IconSource != "favicon" && (Uri.TryCreate(agent.IconSource, UriKind.Absolute, out var custom) == false || custom.Scheme != Uri.UriSchemeHttps || custom.UserInfo.Length != 0))
                return StudioIcons.Create("M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 M3 12 L21 12 M12 3 C6 7 6 17 12 21 C18 17 18 7 12 3", Brushes.LightSlateGray, 16);

            var source = agent.IconSource == "favicon"
                ? null
                : new Uri(agent.IconSource);

            return new ProviderFaviconView(_iconClient, provider, _lifetime.Token, source);
        }

        private Control IconFor(AgentDefinitionDto agent)
        {
            var key = agent.Url + "|" + agent.IconSource;
            if (_iconKeys.TryGetValue(agent.Id, out var previous) && previous == key && _icons.TryGetValue(agent.Id, out var retained))
                return retained;
            if (_icons.Remove(agent.Id, out var old))
                old.Dispose();
            _iconKeys.Remove(agent.Id);
            var icon = CreateIcon(agent);
            if (icon is ProviderFaviconView favicon)
            {
                _icons[agent.Id] = favicon;
                _iconKeys[agent.Id] = key;
            }

            return icon;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            UpdateSleep();
            _sleepIndicators.Clear();
            CancelDrag();
            _lifetime.Cancel();
            foreach (var icon in _icons.Values)
                icon.Dispose();
            _icons.Clear();
            _iconKeys.Clear();
            _lifetime.Dispose();
            _iconClient.Dispose();
        }

        private void BeginDrag(object? sender, PointerPressedEventArgs args)
        {
            if (sender is not Button handle || args.GetCurrentPoint(handle).Properties.IsLeftButtonPressed == false)
                return;

            var button = handle.GetVisualAncestors().OfType<Button>().FirstOrDefault();
            if (button == null)
                return;

            CancelDrag();
            _dragged = false;
            _dragButton = button;
            _dragHandle = handle;
            _pointer = args.Pointer;
            _start = args.GetPosition(_buttons);
            _grabOffset = args.GetPosition(button);
            _target = -1;
            args.Handled = true;
            args.Pointer.Capture(handle);
        }

        private void MoveDrag(object? sender, PointerEventArgs args)
        {
            if (_dragButton == null)
                return;

            var point = args.GetPosition(_buttons);
            _dragViewportPoint = args.GetPosition(_scroller.Viewer);
            if (_dragged == false && Math.Abs(point.X - _start.X) < 5 && Math.Abs(point.Y - _start.Y) < 5)
                return;

            if (_dragged == false)
            {
                var size = _dragButton.Bounds.Size;

                var scale = TopLevel.GetTopLevel(this)?.RenderScaling
                    ?? 1;

                _dragBitmap = new RenderTargetBitmap(
                    new PixelSize((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale)),
                    new Vector(96 * scale, 96 * scale));

                _dragBitmap.Render(_dragButton);
                _dragImage.Source = _dragBitmap;
                _dragImage.Width = size.Width;
                _dragImage.Height = size.Height;
                _dragImage.IsVisible = true;
                _dragButton.Opacity = 0;
                _dragged = true;
                Pop(_dragImage, true);
            }

            PositionDrag();
        }

        private void PositionDrag()
        {
            if (_dragged == false)
                return;
            var point = _scroller.Viewer.TranslatePoint(_dragViewportPoint, _buttons);
            if (point.HasValue == false)
                return;
            Canvas.SetLeft(_dragImage, point.Value.X - _grabOffset.X);
            Canvas.SetTop(_dragImage, point.Value.Y - _grabOffset.Y);
            Preview(point.Value);
        }

        private void Preview(Point point)
        {
            _target = -1;
            _samePosition = false;
            _marker.IsVisible = false;
            var viewportPoint = _buttons.TranslatePoint(point, _scroller.Viewer);
            if (viewportPoint.HasValue == false || new Rect(_scroller.Viewer.Bounds.Size).Contains(viewportPoint.Value) == false
                || new Rect(_buttons.Bounds.Size).Contains(point) == false || _buttons.Children.Count == 0)
            {
                _hint.Text = "Release outside the button area to keep the original order.";

                return;
            }

            var buttons = _buttons.Children.OfType<Button>().Where(button => button.IsVisible).ToArray();
            var row = buttons.Where(button => point.Y >= button.Bounds.Top && point.Y <= button.Bounds.Bottom + 7).ToArray();
            if (row.Length == 0)
                return;

            var next = row.FirstOrDefault(button => point.X < button.Bounds.Center.X);

            _target = next == null
                ? Array.IndexOf(buttons, row[^1]) + 1
                : Array.IndexOf(buttons, next);

            var from = Array.IndexOf(buttons, _dragButton);

            var destination = _target > from
                ? _target - 1
                : _target;

            _samePosition = destination == from;

            // Convert visible insertion back to the manager's full catalog index.
            var anchor = next
                ?? row[^1];

            var fullIndex = Array.FindIndex(_agents, agent => agent.Id == (string)anchor.Tag!);

            _target = next == null
                ? fullIndex + 1
                : fullIndex;

            if (_samePosition)
            {
                _hint.Text = "Keep current position";

                return;
            }

            _marker.Height = anchor.Bounds.Height;

            var markerX = next == null
                ? anchor.Bounds.Right + 2
                : anchor.Bounds.Left - 4;

            Canvas.SetLeft(_marker, Math.Max(0, markerX));
            Canvas.SetTop(_marker, anchor.Bounds.Top);
            _marker.IsVisible = true;

            _hint.Text = next == null
                ? "Drop after " + _agents.Single(agent => agent.Id == (string)row[^1].Tag!).Name
                : "Drop before " + _agents[_target].Name;
        }

        private void EndDrag(object? sender, PointerReleasedEventArgs args)
        {
            if (_dragButton == null || args.InitialPressMouseButton != MouseButton.Left)
                return;

            if (_dragged)
                Preview(args.GetPosition(_buttons));

            var button = _dragButton;
            var id = button.Tag as string;
            var target = _target;
            var moved = _dragged;
            var unchanged = _samePosition;
            CancelDrag();
            if (moved && id != null && target >= 0 && unchanged == false)
            {
                _dropId = id;
                MoveRequestedEvt?.Invoke(id, target);
                if (_dropId != null)
                {
                    _dropId = null;
                    Pop(button, false);
                }
            }
            else if (moved)
                Pop(button, false);
            args.Handled = true;
        }

        private void Pop(Control control, bool lifting)
        {
            StopPop();
            _popTarget = control;

            _popFrom = lifting
                ? 0.92
                : 0.8;

            _popPeak = lifting
                ? 1.12
                : 1.06;

            _popScale = new ScaleTransform(_popFrom, _popFrom);
            control.RenderTransform = _popScale;
            control.RenderTransformOrigin = RelativePoint.Center;
            _popClock.Restart();
            _popTimer.Start();
        }

        private void AnimatePop()
        {
            var progress = Math.Clamp(_popClock.Elapsed.TotalMilliseconds / 180, 0, 1);

            var scale = progress < 0.55
                ? _popFrom + (_popPeak - _popFrom) * (1 - Math.Pow(1 - progress / 0.55, 3))
                : _popPeak + (1 - _popPeak) * (1 - Math.Pow(1 - (progress - 0.55) / 0.45, 3));

            if (_popScale != null)
                _popScale.ScaleX = _popScale.ScaleY = scale;
            if (progress >= 1)
                StopPop();
        }

        private void StopPop()
        {
            _popTimer.Stop();
            if (_popScale != null)
                _popScale.ScaleX = _popScale.ScaleY = 1;
            _popTarget = null;
            _popScale = null;
        }

        private void CancelDrag()
        {
            StopPop();
            _samePosition = false;
            var button = _dragButton;
            var pointer = _pointer;
            var handle = _dragHandle;
            if (button != null)
            {
                button.Opacity = _disabledIds.Contains((string)button.Tag!)
                    ? 0.45
                    : 1;
            }
            _dragButton = null;
            _dragHandle = null;
            _pointer = null;
            _dragged = false;
            if (handle != null && pointer?.Captured == handle)
                pointer.Capture(null);
            _dragImage.IsVisible = false;
            _dragImage.Source = null;
            _dragBitmap?.Dispose();
            _dragBitmap = null;
            _target = -1;
            _marker.IsVisible = false;
            _hint.Text = "Click an agent to edit; drag its handle to reorder. Save to keep changes.";
        }
    }
}
