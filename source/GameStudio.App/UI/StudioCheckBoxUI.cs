using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    // Native checkbox interaction/automation with the shared caption and live theme brushes.
    /// <summary>Adds Studio captions and theme brushes to the native Avalonia checkbox interaction.</summary>
    internal sealed class StudioCheckBoxUI : CheckBox
    {
        private Border? _indicator;
        private Control? _check;

        public bool AlignPromptIndicator { get; init; }
        public double IndicatorSpacing { get; init; } = 7;

        public StudioCheckBoxUI() : this(false)
        {
        }

        public StudioCheckBoxUI(bool indicatorOnRight)
        {
            base.IsThreeState = false;
            base.MinHeight = 28;
            base.Padding = new Thickness(0);
            base.FontSize = 11;
            base.ContentTemplate = new StudioButtonContentTemplate();
            base.Foreground = StudioTheme.Brush("#DCE7F7");
            base.Cursor = new Cursor(StandardCursorType.Hand);
            base.VerticalContentAlignment = VerticalAlignment.Center;
            base.FocusAdorner = null;

            base.Template = new FuncControlTemplate<CheckBox>((control, _) =>
            {
                _check = StudioIcons.Create(StudioIcons.Check, StudioTheme.Brush("#DCE7F7"), 12);

                _indicator = new Border
                {
                    Width = 16, Height = 16, CornerRadius = new CornerRadius(4),
                    BorderThickness = new Thickness(1), Child = _check,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var caption = new ContentPresenter { VerticalAlignment = VerticalAlignment.Center };
                caption.Bind(ContentPresenter.ContentProperty, control.GetObservable(ContentProperty));
                caption.Bind(ContentPresenter.ContentTemplateProperty, control.GetObservable(ContentTemplateProperty));

                var row = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions(indicatorOnRight
                        ? "*,Auto"
                        : "Auto,*"), ColumnSpacing = IndicatorSpacing
                };

                Grid.SetColumn(_indicator, indicatorOnRight
                    ? 1
                    : 0);
                row.Children.Add(_indicator);
                Grid.SetColumn(caption, indicatorOnRight
                    ? 0
                    : 1);
                row.Children.Add(caption);
                UpdateAppearance();

                return new Border { Background = Brushes.Transparent, Child = row };
            });
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var result = base.ArrangeOverride(finalSize);
            if (!AlignPromptIndicator || base.Content is not StudioIconCaptionView label || _indicator?.Parent is not Grid row)
                return result;

            // The icon centre rounds down. Put the even-height square on the lower
            // pixel when the caption ink falls between two pixel centres.
            foreach (var child in label.Children)
            {
                if (child is Viewbox icon && icon.IsVisible && icon.TranslatePoint(new Point(0, icon.Bounds.Height / 2), row) is Point centre)
                {
                    var bounds = _indicator.Bounds;
                    var lowerCentre = centre.Y + 1 / LayoutHelper.GetLayoutScale(this);
                    _indicator.Arrange(new Rect(bounds.X, lowerCentre - bounds.Height / 2, bounds.Width, bounds.Height));
                    break;
                }
            }

            return result;
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsCheckedProperty || change.Property == IsPointerOverProperty
                || change.Property == IsPressedProperty || change.Property == IsEffectivelyEnabledProperty
                || change.Property == IsFocusedProperty)
                UpdateAppearance();
        }

        private void UpdateAppearance()
        {
            if (_indicator == null || _check == null)
                return;
            var selected = base.IsChecked == true;
            _check.IsVisible = selected;

            _indicator.Background = StudioTheme.Brush(base.IsPressed || selected
                ? "#183E60"
                : base.IsPointerOver
                ? "#182437"
                : "#0D1725");

            _indicator.BorderBrush = StudioTheme.Brush(base.IsFocused
                ? "#DCE7F7"
                : selected || base.IsPointerOver
                ? "#4A96CB"
                : "#45627F");

            base.Opacity = base.IsEffectivelyEnabled
                ? 1
                : 0.45;
        }
    }
}
