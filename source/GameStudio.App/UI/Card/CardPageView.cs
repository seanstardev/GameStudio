using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameStudio.App
{
    /// <summary>Keeps commands outside the scrolling card list and preserves the reading position across layout changes.</summary>
    internal sealed class CardPageView : Border
    {
        public const double DefaultCommandWidth = 112;

        private readonly Grid _layout;
        private readonly Control _commands;
        private readonly Control _items;
        private readonly Border _divider;
        private ConnectedCardDividerView? _connection;
        private Control? _connectedCommand;
        private IReadOnlyList<Control> _connectedCommands = Array.Empty<Control>();
        private readonly ScrollViewer _vertical;
        private readonly double _commandWidth;
        private bool _isVertical;
        private bool _restorePending;
        private Control? _anchorItem;
        private int _anchorIndex;
        private double _anchorFraction;
        public ThinScrollView Scroller { get; }

        public ScrollViewer CurrentViewer
            => _isVertical
                ? _vertical
                : Scroller.Viewer;

        public CardPageView(Control commands, Control items)
            : this(commands, items, DefaultCommandWidth)
        {
        }

        public CardPageView(Control commands, Control items, double commandWidth)
        {
            ArgumentNullException.ThrowIfNull(commands);
            ArgumentNullException.ThrowIfNull(items);
            if (double.IsFinite(commandWidth) == false || commandWidth < 1)
                throw new ArgumentOutOfRangeException(nameof(commandWidth));

            _commandWidth = commandWidth;
            base.BorderBrush = StudioTheme.Brush("#4AA5CE");
            base.BorderThickness = new Thickness(1, 0, 1, 1);
            base.CornerRadius = new CornerRadius(0, 0, StudioTabHeaderView.CornerSize, StudioTabHeaderView.CornerSize);
            base.Background = StudioTheme.Brush("#0D1725");
            base.Padding = new Thickness(8);
            _commands = commands;
            _items = items;
            var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("112,1,*"), ColumnSpacing = 8 };
            layout.ColumnDefinitions[0].Width = new GridLength(_commandWidth);
            _layout = layout;
            commands.VerticalAlignment = VerticalAlignment.Top;
            commands.HorizontalAlignment = HorizontalAlignment.Stretch;
            layout.Children.Add(commands);
            var divider = new Border { Width = 1, Background = StudioTheme.Brush("#2A4058") };
            _divider = divider;
            Grid.SetColumn(divider, 1);
            layout.Children.Add(divider);
            Scroller = new ThinScrollView(items);
            Grid.SetColumn(Scroller, 2);
            layout.Children.Add(Scroller);

            _vertical = new ScrollViewer
            {
                IsVisible = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };

            layout.Children.Add(_vertical);
            base.Child = layout;

            base.LayoutUpdated += (_, _) =>
            {
                RestoreScroll();
                _connection?.InvalidateVisual();
            };

            Scroller.Rail.PropertyChanged += (_, args) =>
            {
                if (_isVertical == false && args.Property == IsVisibleProperty)
                    base.Padding = new Thickness(8, 8, 8, Scroller.Rail.IsVisible
                        ? 0
                        : 8);
            };
        }

        public void ConnectCommand(Control selected, IReadOnlyList<Control> commands)
        {
            ArgumentNullException.ThrowIfNull(selected);
            ArgumentNullException.ThrowIfNull(commands);
            _connectedCommand = selected;
            _connectedCommands = commands;
            if (_connection == null)
            {
                _connection = new ConnectedCardDividerView();
                _layout.Children.Add(_connection);
                _divider.IsVisible = false;
            }
            ArrangeConnection();
        }

        private void ArrangeConnection()
        {
            // Connected headings end at the divider. Keep the gap on the cards' side only.
            _layout.RowSpacing = _isVertical && _connection == null
                ? 8
                : 0;

            if (_connection == null || _connectedCommand == null)
                return;

            _vertical.Margin = _isVertical
                ? new Thickness(0, 8, 0, 0)
                : default;

            Grid.SetColumnSpan(_connection, _isVertical
                ? 1
                : 2);

            Grid.SetRowSpan(_connection, _isVertical
                ? 2
                : 1);

            _connection.SetSelection(_connectedCommand, _connectedCommands, _isVertical);
        }

        public void SetVertical(bool vertical)
        {
            if (_isVertical == vertical)
                return;

            PreserveScrollAnchor();
            _isVertical = vertical;

            Scroller.Viewer.Content = null;
            _vertical.Content = null;
            Scroller.IsVisible = vertical == false;
            _vertical.IsVisible = vertical;

            base.Padding = new Thickness(8, 8, 8, vertical || Scroller.Rail.IsVisible == false
                ? 8
                : 0);

            _layout.ColumnDefinitions = new ColumnDefinitions(vertical
                ? "*"
                : "112,1,*");

            if (vertical == false)
                _layout.ColumnDefinitions[0].Width = new GridLength(_commandWidth);

            _layout.RowDefinitions = new RowDefinitions(vertical
                ? "Auto,1,*"
                : "*");

            _layout.ColumnSpacing = vertical
                ? 0
                : 8;

            _divider.Width = vertical
                ? double.NaN
                : 1;

            _divider.Height = vertical
                ? 1
                : double.NaN;

            Grid.SetColumn(_commands, 0);
            Grid.SetRow(_commands, 0);
            Grid.SetColumn(_divider, vertical
                ? 0
                : 1);

            Grid.SetRow(_divider, vertical
                ? 1
                : 0);

            Grid.SetColumn(Scroller, vertical
                ? 0
                : 2);

            Grid.SetRow(Scroller, 0);
            Grid.SetColumn(_vertical, 0);
            Grid.SetRow(_vertical, 2);
            if (vertical)
                _vertical.Content = _items;
            else
                Scroller.Viewer.Content = _items;

            ArrangeConnection();

            Dispatcher.UIThread.Post(() =>
            {
                base.UpdateLayout();
                RestoreScroll();
            }, DispatcherPriority.Loaded);
        }

        public void PreserveScrollAnchor()
        {
            if (_restorePending)
                return;

            _anchorItem = null;

            var offset = _isVertical
                ? _vertical.Offset.Y
                : Scroller.Viewer.Offset.X;

            var index = 0;
            var fraction = 0d;
            if (_items is Panel panel)
            {
                for (var current = 0; current < panel.Children.Count; current++)
                {
                    var bounds = panel.Children[current].Bounds;

                    var start = _isVertical
                        ? bounds.Y
                        : bounds.X;

                    var length = _isVertical
                        ? bounds.Height
                        : bounds.Width;

                    if (start + length > offset + 1)
                    {
                        index = current;
                        _anchorItem = panel.Children[current];
                        fraction = Math.Clamp((offset - start) / Math.Max(1, length), 0, 1);

                        break;
                    }
                }
            }
            _anchorIndex = index;
            _anchorFraction = fraction;
            _restorePending = true;
        }

        private void RestoreScroll()
        {
            if (_restorePending == false || base.IsEffectivelyVisible == false || _items is not Panel entries || entries.Children.Count == 0)
                return;

            var viewer = CurrentViewer;

            if (viewer.Viewport.Width <= 0 || viewer.Viewport.Height <= 0)
                return;
            _restorePending = false;

            var retainedIndex = _anchorItem == null
                ? -1
                : entries.Children.IndexOf(_anchorItem);

            if (retainedIndex < 0 && _anchorItem?.Tag is string identity)
            {
                for (var index = 0; index < entries.Children.Count; index++)
                {
                    if (entries.Children[index].Tag is string candidate && candidate == identity)
                    {
                        retainedIndex = index;

                        break;
                    }
                }
            }

            var anchor = entries.Children[retainedIndex >= 0
                ? retainedIndex
                : Math.Min(_anchorIndex, entries.Children.Count - 1)];

            _anchorItem = null;
            if (_isVertical)
                viewer.Offset = new Vector(0, anchor.Bounds.Y + _anchorFraction * anchor.Bounds.Height);
            else
                viewer.Offset = new Vector(anchor.Bounds.X + _anchorFraction * anchor.Bounds.Width, 0);
        }

        public void Reveal(Control item)
        {
            ArgumentNullException.ThrowIfNull(item);
            _restorePending = false;
            _anchorItem = null;
            item.BringIntoView();
        }
    }
}
