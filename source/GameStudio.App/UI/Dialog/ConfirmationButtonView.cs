using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameStudio.App
{
    // Fixed-size confirmation: a brief vector check replaces the label without moving neighbours.
    internal sealed class ConfirmationButtonView : Button
    {
        protected override Type StyleKeyOverride
            => typeof(Button);

        private Control _normal;
        public Control NormalContent
            => _normal;

        private readonly Grid _content = new() { Height = 20 };
        private readonly Control _tick = StudioIcons.Create(StudioIcons.Check, Brushes.LightGreen, 19);
        private readonly ScaleTransform _scale = new(1, 1);
        private readonly DispatcherTimer _animation = new() { Interval = TimeSpan.FromMilliseconds(16) };
        private readonly DispatcherTimer _reset = new() { Interval = TimeSpan.FromMilliseconds(1000) };
        private DateTime _started;

        public ConfirmationButtonView(string label, string? icon = null, double iconSize = 15)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(label);
            var labelView = new StudioCaptionView { Text = label, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            if (icon == null)
                _normal = labelView;
            else
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(StudioIcons.Create(icon, StudioTheme.Brush("#BED3EC"), iconSize));
                row.Children.Add(labelView);
                _normal = row;
            }

            _content.Children.Add(_normal);
            _tick.IsVisible = false;
            _tick.RenderTransform = _scale;
            _tick.RenderTransformOrigin = RelativePoint.Center;
            _content.Children.Add(_tick);
            base.Content = _content;
            base.HorizontalContentAlignment = HorizontalAlignment.Center;
            Avalonia.Automation.AutomationProperties.SetName(this, label);

            _animation.Tick += (_, _) =>
            {
                var progress = Math.Min(1, (DateTime.UtcNow - _started).TotalMilliseconds / 180);
                _scale.ScaleX = _scale.ScaleY = 0.65 + 0.35 * (1 - Math.Pow(1 - progress, 3));

                if (progress >= 1)
                    _animation.Stop();
            };

            _reset.Tick += (_, _) => ResetFeedback();
            base.DetachedFromVisualTree += (_, _) => ResetFeedback();
        }

        public void SetPresentation(string label, Control content)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(label);
            ArgumentNullException.ThrowIfNull(content);
            ResetFeedback();
            _content.Children.Remove(_normal);
            _normal = content;
            _content.Height = double.NaN;
            _content.MinHeight = 20;
            _content.Children.Insert(0, _normal);
            Avalonia.Automation.AutomationProperties.SetName(this, label);
        }

        public void Confirm()
        {
            ResetFeedback();
            _content.Width = Math.Max(0, _content.Bounds.Width);
            _normal.IsVisible = false;
            _tick.IsVisible = true;
            _scale.ScaleX = _scale.ScaleY = 0.65;
            _started = DateTime.UtcNow;
            _animation.Start();
            _reset.Start();
        }

        public void ResetFeedback()
        {
            _animation.Stop();
            _reset.Stop();
            _tick.IsVisible = false;
            _normal.IsVisible = true;
            _content.Width = double.NaN;
            _scale.ScaleX = _scale.ScaleY = 1;
        }

    }
}
