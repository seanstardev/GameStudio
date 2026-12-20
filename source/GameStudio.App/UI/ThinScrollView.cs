using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace GameStudio.App
{
    /// <summary>Reserves a six-DIP rail beside or below content so the scrollbar never covers it or grows on hover.</summary>
    internal sealed class ThinScrollView : Grid
    {
        public ScrollViewer Viewer { get; }
        public ScrollBar Rail { get; }

        public ThinScrollView(Control content)
            : this(content, Orientation.Horizontal)
        {
        }

        public ThinScrollView(Control content, Orientation orientation)
        {
            ArgumentNullException.ThrowIfNull(content);
            if (Enum.IsDefined(orientation) == false)
                throw new ArgumentOutOfRangeException(nameof(orientation));

            var horizontal = orientation == Orientation.Horizontal;
            if (horizontal)
                base.RowDefinitions = new RowDefinitions("*,Auto");
            else
                base.ColumnDefinitions = new ColumnDefinitions("*,Auto");

            Viewer = new ScrollViewer
            {
                Content = content,
                HorizontalScrollBarVisibility = horizontal
                    ? ScrollBarVisibility.Hidden
                    : ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = horizontal
                    ? ScrollBarVisibility.Disabled
                    : ScrollBarVisibility.Hidden,
                VerticalContentAlignment = VerticalAlignment.Stretch
            };

            Rail = new ScrollBar
            {
                Orientation = orientation, Cursor = new Cursor(StandardCursorType.Arrow),
                Margin = horizontal
                    ? new Thickness(0, 4, 0, 0)
                    : new Thickness(4, 0, 0, 0), SmallChange = 24, IsVisible = false, Focusable = true,
                Template = CreateTemplate(orientation)
            };

            var synchronizing = false;

            Rail.KeyDown += (_, args) =>
            {
                var next = args.Key switch
                {
                    Key.Left when horizontal => Rail.Value - Rail.SmallChange,
                    Key.Right when horizontal => Rail.Value + Rail.SmallChange,
                    Key.Up when horizontal == false => Rail.Value - Rail.SmallChange,
                    Key.Down when horizontal == false => Rail.Value + Rail.SmallChange,
                    Key.PageUp => Rail.Value - Rail.LargeChange,
                    Key.PageDown => Rail.Value + Rail.LargeChange,
                    Key.Home => 0,
                    Key.End => Rail.Maximum,
                    _ => double.NaN
                };

                if (double.IsNaN(next) == false)
                {
                    Rail.Value = Math.Clamp(next, 0, Rail.Maximum);
                    args.Handled = true;
                }
            };

            Rail.PointerPressed += (_, args) =>
            {
                if (args.Source is Visual source && source.GetSelfAndVisualAncestors().OfType<Thumb>().Any())
                    return;
                if (args.GetCurrentPoint(Rail).Properties.IsLeftButtonPressed == false)
                    return;

                var fraction = horizontal
                    ? args.GetPosition(Rail).X / Math.Max(1, Rail.Bounds.Width)
                    : args.GetPosition(Rail).Y / Math.Max(1, Rail.Bounds.Height);

                Rail.Value = Math.Clamp(fraction * (Rail.Maximum + Rail.ViewportSize) - Rail.ViewportSize / 2, 0, Rail.Maximum);
                Rail.Focus();
                args.Handled = true;
            };

            Viewer.PointerWheelChanged += (_, args) =>
            {
                if (Rail.IsVisible == false || args.Handled)
                    return;

                var delta = horizontal && args.Delta.X != 0
                    ? args.Delta.X
                    : args.Delta.Y;

                Rail.Value = Math.Clamp(Rail.Value - delta * 48, 0, Rail.Maximum);
                args.Handled = true;
            };

            Rail.PropertyChanged += (_, args) =>
            {
                if (synchronizing == false && args.Property == ScrollBar.ValueProperty)
                    Viewer.Offset = horizontal
                        ? new Vector(Rail.Value, 0)
                        : new Vector(0, Rail.Value);
            };

            Viewer.PropertyChanged += (_, args) =>
            {
                if (args.Property != ScrollViewer.ExtentProperty && args.Property != ScrollViewer.ViewportProperty
                    && args.Property != ScrollViewer.OffsetProperty)
                    return;

                synchronizing = true;

                var viewport = horizontal
                    ? Viewer.Viewport.Width
                    : Viewer.Viewport.Height;

                var extent = horizontal
                    ? Viewer.Extent.Width
                    : Viewer.Extent.Height;

                Rail.Maximum = Math.Max(0, extent - viewport);
                Rail.ViewportSize = viewport;
                Rail.LargeChange = Math.Max(24, viewport * 0.8);
                Rail.IsVisible = Rail.Maximum > 1;

                Rail.Value = horizontal
                    ? Viewer.Offset.X
                    : Viewer.Offset.Y;

                synchronizing = false;
            };

            if (horizontal)
            {
                Rail.Height = Rail.MinHeight = 6;
                Grid.SetRow(Rail, 1);
            }
            else
            {
                Rail.Width = Rail.MinWidth = 6;
                Grid.SetColumn(Rail, 1);
            }

            base.Children.Add(Viewer);
            base.Children.Add(Rail);
        }

        internal static FuncControlTemplate<ScrollBar> CreateTemplate(Orientation orientation, bool nativePaging = false)
        {
            var horizontal = orientation == Orientation.Horizontal;

            return new FuncControlTemplate<ScrollBar>((bar, scope) =>
            {
                var thumb = new Thumb
                {
                    MinWidth = horizontal
                        ? 24
                        : 0,
                    MinHeight = horizontal
                        ? 0
                        : 24,
                    Cursor = new Cursor(StandardCursorType.Arrow),
                    Template = new FuncControlTemplate<Thumb>((_, _) => new Border
                    {
                        Background = StudioTheme.Brush("#68879F"), CornerRadius = new CornerRadius(3)
                    })
                };

                var track = new Track { Name = "PART_Track", Orientation = orientation, IsDirectionReversed = horizontal == false, Thumb = thumb };
                if (nativePaging)
                {
                    // Preserve Avalonia's own page-click/repeat handling in built-in viewers.
                    track.DecreaseButton = PageButton("PART_PageUpButton");
                    track.IncreaseButton = PageButton("PART_PageDownButton");
                }
                track.Bind(Track.MinimumProperty, new Binding(nameof(ScrollBar.Minimum)) { Source = bar });
                track.Bind(Track.MaximumProperty, new Binding(nameof(ScrollBar.Maximum)) { Source = bar });
                track.Bind(Track.ValueProperty, new Binding(nameof(ScrollBar.Value)) { Source = bar, Mode = BindingMode.TwoWay });
                track.Bind(Track.ViewportSizeProperty, new Binding(nameof(ScrollBar.ViewportSize)) { Source = bar });
                scope.Register("PART_Track", track);

                RepeatButton PageButton(string name)
                {
                    var button = new RepeatButton
                    {
                        Name = name, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
                        Cursor = new Cursor(StandardCursorType.Arrow), Focusable = false,
                        Template = new FuncControlTemplate<RepeatButton>((_, _) => new Border { Background = Avalonia.Media.Brushes.Transparent })
                    };

                    scope.Register(name, button);

                    return button;
                }

                return new Border { Background = StudioTheme.Brush("#1B2B3C"), CornerRadius = new CornerRadius(3), Child = track };
            });
        }
    }
}
