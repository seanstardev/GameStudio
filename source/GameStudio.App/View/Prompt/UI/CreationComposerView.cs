using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Keeps the same prompt input attached when the starting point, history or available space changes.</summary>
    internal sealed class CreationComposerView : Panel
    {
        private readonly TextBox _input;
        private Size _lastInputSize;
        private bool _restoringPosition;

        private readonly Border _card = new() { Padding = new Thickness(9), CornerRadius = new CornerRadius(9), ClipToBounds = true,
            Background = StudioTheme.Brush("#142235"), BorderBrush = StudioTheme.Brush("#334C65"), BorderThickness = new Thickness(1) };

        private readonly Grid _details = new() { ColumnSpacing = 10, RowSpacing = 7 };
        private readonly StudioCaptionView _name = new() { FontWeight = FontWeight.SemiBold, FontSize = 13, LineHeight = 16, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly StudioCaptionView _included = new() { Text = "Included with Create game", FontSize = 11, LineHeight = 14, VerticalAlignment = VerticalAlignment.Center, Foreground = StudioTheme.Brush("#9AB1CC") };
        private readonly StartingPointBadgeView _badge = new();
        private readonly Grid _title = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 7 };
        private readonly StackPanel _words = new() { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };

        private readonly Button _view = ActionButtonStyle.Preview("View starting point", ActionButtonStyle.CompactHeight);

        private Control? _thumbnail;
        private ResourceBundleDto? _resource;
        private bool _shown;
        private bool _narrow;
        private string _layout = "";
        public event Action<ResourceBundleDto>? PreviewRequestedEvt;
        public string Presentation
            => _layout;

        public CreationComposerView(TextBox input)
        {
            _input = input
                ?? throw new ArgumentNullException(nameof(input));

            var fileIcon = StudioIcons.Create(StudioIcons.HtmlFile, Brushes.LightSteelBlue, 20);
            AutomationProperties.SetAutomationId(fileIcon, "StartingPointHtmlIcon");
            _title.Children.Add(fileIcon);
            Grid.SetColumn(_name, 1);
            _title.Children.Add(_name);
            _card.Child = _details;
            base.Children.Add(_card);
            base.Children.Add(input);
            _card.IsVisible = false;
            AutomationProperties.SetAutomationId(_card, "StartingPointCard");
            AutomationProperties.SetAutomationId(_view, "StartingPointView");
            _view.Click += (_, _) => { if (_resource != null) PreviewRequestedEvt?.Invoke(_resource); };
        }

        public void SetResource(ResourceBundleDto? resource, bool shown)
        {
            if (ReferenceEquals(_resource, resource) && _shown == shown)
                return;
            var changedResource = ReferenceEquals(_resource, resource) == false || _thumbnail == null;
            _resource = resource;
            _shown = shown;
            _card.IsVisible = shown;

            _name.Text = resource?.Name
                ?? "Starting point unavailable";

            ToolTip.SetTip(_name, _name.Text);
            _view.IsEnabled = resource != null;
            ToolTip.SetTip(_view, resource == null
                ? "Restore this game's starting-point resource before posting."
                : "View " + resource.Name);

            _included.Text = resource == null
                ? "Restore the local resource before posting."
                : "Included with Create game";

            if (changedResource)
            {
                _thumbnail = resource == null
                    ? StudioIcons.Create(StudioIcons.HtmlFile, Brushes.LightSteelBlue, 36)
                    : new ResourceThumbnailView(resource, width: 96, height: 60);

                _layout = "";
            }
            InvalidateMeasure();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsFinite(availableSize.Width)
                ? availableSize.Width
                : 800;

            var height = double.IsFinite(availableSize.Height)
                ? availableSize.Height
                : 280;

            if (_shown)
            {
                var layout = height < 190 || width < 340
                    ? "Short preview"
                    : "Attached preview";

                Configure(layout, width < 340);
                _card.Measure(new Size(Math.Max(0, width - 16), Math.Max(0, CardHeight - 6)));
            }

            var inputSize = new Size(width, Math.Max(0, height - (_shown
                ? CardHeight
                : 0)));

            if (_lastInputSize != inputSize)
            {
                PreserveReadingPosition();
                _lastInputSize = inputSize;
            }

            _input.Measure(inputSize);

            return new Size(width, height);
        }

        // Follow a visible caret, but leave someone reading earlier lines at the same passage.
        private void PreserveReadingPosition()
        {
            if (_restoringPosition || string.IsNullOrEmpty(_input.Text)
                || _input.FindDescendantOfType<ScrollViewer>() is not { } scroll || scroll.Viewport.Height <= 0
                || _input.FindDescendantOfType<TextPresenter>() is not { } presenter)
                return;

            var text = _input.Text;
            var caret = _input.CaretIndex;
            var layout = presenter.TextLayout;
            var top = scroll.Offset.Y;
            var position = layout.HitTestTextPosition(caret);
            var follow = position.Top >= top - 1 && position.Bottom <= top + scroll.Viewport.Height + 1;
            var anchor = layout.HitTestPoint(new Point(0, top + 1)).TextPosition;
            var inset = top - layout.HitTestTextPosition(anchor).Y;
            _restoringPosition = true;

            Dispatcher.UIThread.Post(() =>
            {
                _restoringPosition = false;
                if (_input.Text != text || _input.CaretIndex != caret || TopLevel.GetTopLevel(_input) == null)
                    return;

                var next = presenter.TextLayout;
                var offset = next.HitTestTextPosition(anchor).Y + inset;
                if (follow)
                {
                    var current = next.HitTestTextPosition(caret);
                    offset = Math.Min(current.Top, Math.Max(offset, current.Bottom - scroll.Viewport.Height));
                }
                scroll.Offset = new Vector(scroll.Offset.X, Math.Max(0, offset));
            }, DispatcherPriority.Loaded);
        }

        private double CardHeight
            => _layout == "Short preview"
                ? 54
                : 98;

        protected override Size ArrangeOverride(Size finalSize)
        {
            var height = _shown
                ? Math.Min(CardHeight, Math.Max(0, finalSize.Height - 30))
                : 0;

            if (_shown)
                _card.Arrange(new Rect(8, 6, Math.Max(0, finalSize.Width - 16), Math.Max(0, height - 6)));
            _input.Arrange(new Rect(0, height, finalSize.Width, Math.Max(0, finalSize.Height - height)));

            return finalSize;
        }

        private void Configure(string layout, bool narrow)
        {
            if (_layout == layout && _narrow == narrow)
                return;
            _layout = layout;
            _narrow = narrow;
            var shortPreview = layout == "Short preview";

            _card.Padding = shortPreview
                ? new Thickness(9, 5)
                : new Thickness(9);

            _name.FontSize = shortPreview
                ? 12
                : 13;

            _badge.Caption.FontSize = shortPreview
                ? 12
                : 11;

            _badge.Caption.LineHeight = shortPreview
                ? 16
                : 14;

            _name.SharedBaseline = shortPreview;
            _badge.Caption.SharedBaseline = shortPreview;

            _details.Children.Clear();
            _words.Children.Clear();
            _included.IsVisible = shortPreview == false;
            _badge.IsVisible = narrow == false;
            _view.IsVisible = narrow == false;
            _details.RowDefinitions = new RowDefinitions("*");

            _details.ColumnDefinitions = new ColumnDefinitions(narrow
                ? "*"
                : shortPreview
                    ? "*,Auto,Auto"
                    : "Auto,*,Auto");

            if (shortPreview)
            {
                Place(_title, 0, 0);
                if (narrow == false)
                {
                    Place(_badge, 0, 1);
                    Place(_view, 0, 2);
                }
            }
            else
            {
                _words.Children.Add(_title);
                _words.Children.Add(_badge);
                _words.Children.Add(_included);
                if (_thumbnail != null)
                    Place(_thumbnail, 0, 0);
                Place(_words, 0, 1);
                Place(_view, 0, 2);
            }
            AutomationProperties.SetName(_card, "Starting point: " + (_resource?.Name
                ?? "unavailable") + ", " + layout);
        }

        private void Place(Control control, int row, int column)
        {
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            _details.Children.Add(control);
        }
    }
}
