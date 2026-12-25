using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace GameStudio.App
{
    // Both request modes share one layout and a trailing upload/busy slot.
    internal sealed class PromptUploadLabelView : Grid
    {
        private readonly Control _icon;
        private readonly StudioCaptionView _caption = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        private readonly BusyIndicatorView _spinner = new(PromptRequestStyle.DisabledUploadForeground);

        private readonly TextBlock _warning = new()
        {
            Text = "Not recommended with this agent", FontSize = 10, FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.Brush("#F6C97D"), HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false
        };

        public bool ShowWarning
        {
            get
                => _warning.IsVisible;
            set
            {
                if (value == _warning.IsVisible)
                    return;

                _warning.IsVisible = value;
                if (value)
                    base.Children.Add(_warning);
                else
                    base.Children.Remove(_warning);
            }
        }

        private bool _busy;

        public PromptUploadLabelView(PromptRequestModeEnum mode)
        {
            // Dim the icons once. The trailing alignment wrapper must not dim the upload or spinner again.
            base.Styles.Add(new Style(selector => selector.Is<Viewbox>().Class(":disabled"))
            {
                Setters = { new Setter(Visual.OpacityProperty, 0.8) }
            });

            const double size = PromptRequestStyle.UploadIconSize;
            var row = new StudioIconCaptionView { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(StudioIcons.Create(PromptRequestStyle.Icon(mode), StudioTheme.Brush("#F0F7FA"), size));
            _caption.Text = PromptRequestStyle.Title(mode);
            row.Children.Add(_caption);
            _icon = StudioIcons.Create(StudioIcons.Upload, StudioTheme.Brush("#F0F7FA"), size);
            var slot = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
            slot.Children.Add(_icon);
            _spinner.HorizontalAlignment = HorizontalAlignment.Center;
            _spinner.VerticalAlignment = VerticalAlignment.Center;
            slot.Children.Add(_spinner);

            row.Children.Add(new Viewbox
            {
                Width = size, Height = size, Child = slot, Opacity = 1, VerticalAlignment = VerticalAlignment.Center
            });

            row.HorizontalAlignment = HorizontalAlignment.Center;
            // Keep the action centred whether or not the advisory is visible.
            _warning.VerticalAlignment = VerticalAlignment.Center;
            _warning.RenderTransform = new TranslateTransform(0, 17);
            base.HorizontalAlignment = HorizontalAlignment.Stretch;
            base.VerticalAlignment = VerticalAlignment.Center;
            base.Children.Add(row);

            base.AttachedToVisualTree += (_, _) => UpdateSpinner();
            base.DetachedFromVisualTree += (_, _) => _spinner.SetActive(false);
            base.EffectiveViewportChanged += (_, _) => UpdateSpinner();
            SetBusy(false);
        }

        // Measure the action row independently of advisory text and temporary confirmation feedback.
        public void SetProjectAction(string title, bool creating)
        {
            if (_caption.Text == title)
                return;

            _caption.Text = title;
            var row = (StudioIconCaptionView)base.Children[0];

            var icon = StudioIcons.Create(PromptRequestStyle.Icon(PromptRequestModeEnum.Project, creating),
                StudioTheme.Brush("#F0F7FA"), PromptRequestStyle.UploadIconSize);

            icon.IsVisible = row.Children[0].IsVisible;
            row.Children[0] = icon;
        }

        public double MeasureAction(double pairWidth)
        {
            var row = (StudioIconCaptionView)base.Children[0];
            var compact = pairWidth < ComposerLayoutStyle.CompactUploadWidth;
            var iconsOnly = pairWidth < ComposerLayoutStyle.IconUploadThreshold;
            row.Children[0].IsVisible = !compact || iconsOnly;
            row.Children[1].IsVisible = !iconsOnly;

            row.Spacing = compact
                ? 3
                : pairWidth < 310
                    ? 4
                    : 8;

            row.Measure(Size.Infinity);

            return row.DesiredSize.Width;
        }

        public void SetButtonSize(bool inline, double projectWidth, bool iconsOnly)
        {
            if (!inline)
                MeasureAction(double.PositiveInfinity);

            _warning.RenderTransform = new TranslateTransform(0, inline
                ? 14
                : 17);

            if (iconsOnly)
                _warning.Text = "!";
            else if (inline && projectWidth < 168)
                _warning.Text = "Not recommended";
            else
                _warning.Text = "Not recommended with this agent";
        }

        public void SetBusy(bool busy)
        {
            _busy = busy;
            _icon.IsVisible = busy == false;
            UpdateSpinner();
        }

        private void UpdateSpinner()
            => _spinner.SetActive(_busy && base.IsEffectivelyVisible && TopLevel.GetTopLevel(this) != null);
    }
}
