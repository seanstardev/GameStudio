using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace GameStudio.App
{
    /// <summary>Tracks pointer movement and insertion feedback during a game tab reorder.</summary>
    internal sealed class GameTabDrag
    {
        private readonly Control _root;
        private readonly StackPanel _strip;
        private readonly ThinScrollView _scroll;
        private readonly Image _image = new() { Opacity = 0.94, IsVisible = false, IsHitTestVisible = false };

        private readonly Border _marker = new()
        {
            Width = 2, Height = 26, CornerRadius = new CornerRadius(1), Background = StudioTheme.Brush("#4AA5CE"),
            IsVisible = false, IsHitTestVisible = false
        };

        private readonly DispatcherTimer _edgeScroll = new() { Interval = TimeSpan.FromMilliseconds(33) };
        private RenderTargetBitmap? _bitmap;
        private IPointer? _pointer;
        private Button? _select;
        private StudioTabHeaderView? _frame;
        private string? _id;
        private string? _before;
        private string? _suppressClick;
        private Point _start;
        private Point _lastPoint;
        private double _grabX;
        private bool _dragged;
        private bool _valid;

        public Canvas Overlay { get; } = new() { IsHitTestVisible = false, ClipToBounds = true, ZIndex = 20 };

        public bool IsTracking
            => _id != null;

        public event Action<string, string?>? MoveRequestedEvt;
        public event Action? FinishedEvt;

        public GameTabDrag(Control root, StackPanel strip, ThinScrollView scroll)
        {
            _root = root
                ?? throw new ArgumentNullException(nameof(root));

            _strip = strip
                ?? throw new ArgumentNullException(nameof(strip));

            _scroll = scroll
                ?? throw new ArgumentNullException(nameof(scroll));

            Overlay.Children.Add(_image);
            Overlay.Children.Add(_marker);
            _edgeScroll.Tick += (_, _) => ScrollEdge();
            root.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            root.DetachedFromVisualTree += (_, _) => Cancel(false);
        }

        public void Attach(Button select, StudioTabHeaderView frame, string id)
        {
            ArgumentNullException.ThrowIfNull(select);
            ArgumentNullException.ThrowIfNull(frame);
            ArgumentException.ThrowIfNullOrWhiteSpace(id);

            select.AddHandler(InputElement.PointerPressedEvent, (_, args) => Begin(select, frame, id, args), RoutingStrategies.Tunnel);
            select.AddHandler(InputElement.PointerMovedEvent, (_, args) => Move(args), RoutingStrategies.Tunnel, true);
            select.AddHandler(InputElement.PointerReleasedEvent, (_, args) => End(args), RoutingStrategies.Tunnel, true);

            select.PointerCaptureLost += (_, _) =>
            {
                if (ReferenceEquals(_select, select))
                    Cancel();
            };

            select.KeyDown += (_, args) =>
            {
                if (args.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && args.Key is Key.Left or Key.Right)
                {
                    MoveStep(id, args.Key == Key.Left
                        ? -1
                        : 1);

                    args.Handled = true;
                }
            };
        }

        public bool SuppressClick(string id)
            => _suppressClick == id;

        public void MoveStep(string id, int step)
        {
            var ids = _strip.Children.Select(child => (string)child.Tag!).ToArray();
            var index = Array.IndexOf(ids, id);
            if (index < 0)
                return;

            var target = Math.Clamp(index + step, 0, ids.Length - 1);
            if (target == index)
                return;

            var remaining = ids.Where(item => item != id).ToArray();
            MoveRequestedEvt?.Invoke(id, target < remaining.Length
                ? remaining[target]
                : null);
        }

        private void Begin(Button select, StudioTabHeaderView frame, string id, PointerPressedEventArgs args)
        {
            if (select.IsEffectivelyEnabled == false || args.GetCurrentPoint(select).Properties.IsLeftButtonPressed == false)
                return;

            Cancel(false);
            _select = select;
            _frame = frame;
            _id = id;
            _pointer = args.Pointer;
            _start = _lastPoint = args.GetPosition(_root);
            _grabX = args.GetPosition(frame).X;
        }

        private void Move(PointerEventArgs args)
        {
            if (_id == null || _frame == null || _select == null)
                return;

            _lastPoint = args.GetPosition(_root);
            if (_dragged == false && Math.Abs(_lastPoint.X - _start.X) < 6 && Math.Abs(_lastPoint.Y - _start.Y) < 6)
                return;

            if (_dragged == false)
            {
                var size = _frame.Bounds.Size;
                if (size.Width <= 0 || size.Height <= 0)
                    return;

                var scale = TopLevel.GetTopLevel(_root)?.RenderScaling
                    ?? 1;

                _bitmap = new RenderTargetBitmap(
                    new PixelSize((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale)),
                    new Vector(96 * scale, 96 * scale));

                _bitmap.Render(_frame);
                _image.Source = _bitmap;
                _image.Width = size.Width;
                _image.Height = size.Height;
                _image.IsVisible = true;
                _frame.Opacity = 0.35;
                _dragged = true;
                _pointer?.Capture(_select);
                _edgeScroll.Start();
            }
            Preview();
            args.Handled = true;
        }

        private void Preview()
        {
            _valid = new Rect(_root.Bounds.Size).Contains(_lastPoint);
            _marker.IsVisible = false;
            Canvas.SetLeft(_image, Math.Clamp(_lastPoint.X - _grabX, 0, Math.Max(0, _root.Bounds.Width - _image.Width)));
            Canvas.SetTop(_image, 1);
            var point = _root.TranslatePoint(_lastPoint, _strip);
            if (_valid == false || point == null)
                return;

            var frames = _strip.Children.OfType<StudioTabHeaderView>().ToArray();
            var next = frames.FirstOrDefault(frame => point.Value.X < frame.Bounds.Center.X);
            _before = next?.Tag as string;

            var anchor = next
                ?? frames.LastOrDefault();

            if (anchor == null)
                return;

            var edge = anchor.TranslatePoint(new Point(next == null
                ? anchor.Bounds.Width
                : 0, 0), _root);

            if (edge != null)
            {
                Canvas.SetLeft(_marker, Math.Clamp(edge.Value.X - 2, 0, Math.Max(0, _root.Bounds.Width - 2)));
                Canvas.SetTop(_marker, 3);
                _marker.IsVisible = true;
            }
        }

        private void ScrollEdge()
        {
            if (_dragged == false)
                return;

            var change = _lastPoint.X < 24
                ? -18
                : _lastPoint.X > _root.Bounds.Width - 24
                    ? 18
                    : 0;

            if (_lastPoint.Y >= 0 && _lastPoint.Y <= _root.Bounds.Height && change != 0)
            {
                var viewer = _scroll.Viewer;
                viewer.Offset = new Vector(Math.Clamp(viewer.Offset.X + change, 0, Math.Max(0, viewer.Extent.Width - viewer.Viewport.Width)), 0);
            }
            Preview();
        }

        private void End(PointerReleasedEventArgs args)
        {
            if (_id == null || args.InitialPressMouseButton != MouseButton.Left)
                return;
            if (_dragged == false)
            {
                // Leave ordinary Button release/click handling intact.
                Reset(false, true);

                return;
            }

            _lastPoint = args.GetPosition(_root);
            Preview();
            var id = _id;
            var before = _before;
            var valid = _valid;
            _suppressClick = id;
            args.Handled = true;
            Cancel();
            if (valid)
                MoveRequestedEvt?.Invoke(id, before);
            Dispatcher.UIThread.Post(() => _suppressClick = null, DispatcherPriority.Input);
        }

        private void OnKeyDown(object? sender, KeyEventArgs args)
        {
            if (args.Key == Key.Escape && IsTracking)
            {
                Cancel();
                args.Handled = true;
            }
        }

        public void Cancel(bool notify = true)
        {
            Reset(true, notify);
        }

        private void Reset(bool releasePointer, bool notify)
        {
            var tracked = _id != null;
            var pointer = _pointer;
            var select = _select;
            if (_frame != null)
                _frame.Opacity = 1;
            _id = null;
            _pointer = null;
            _select = null;
            _frame = null;
            _dragged = false;
            _valid = false;
            _edgeScroll.Stop();
            _image.IsVisible = false;
            _image.Source = null;
            _bitmap?.Dispose();
            _bitmap = null;
            _marker.IsVisible = false;
            if (releasePointer && select != null && ReferenceEquals(pointer?.Captured, select))
                pointer?.Capture(null);
            if (tracked && notify)
                FinishedEvt?.Invoke();
        }
    }
}
