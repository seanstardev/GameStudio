using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameStudio.App
{
    internal sealed class PostNoticeView : Border
    {
        private readonly StudioCaptionView _message = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Brush("#FFF0D5") };
        private readonly TranslateTransform _offset = new();
        private readonly ScaleTransform _scale = new(1, 1);
        private readonly DispatcherTimer _animation = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        private readonly DispatcherTimer _dismiss = new() { Interval = TimeSpan.FromSeconds(5) };
        private DateTime _started;
        private bool _closing;

        public event Action? ClearedEvt;

        public PostNoticeView()
        {
            base.IsVisible = false;
            base.IsHitTestVisible = false;
            base.MinHeight = 96;
            base.Background = StudioTheme.Brush("#463018");
            base.BorderBrush = StudioTheme.Brush("#E6AD53");
            base.BorderThickness = new Thickness(1);
            base.CornerRadius = new CornerRadius(8);
            base.Padding = new Thickness(16, 14);
            var transforms = new TransformGroup();
            transforms.Children.Add(_scale);
            transforms.Children.Add(_offset);
            base.RenderTransform = transforms;
            base.RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative);
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
            content.Children.Add(StudioIcons.Create("M12 3 L22 21 L2 21 Z M12 9 L12 14 M12 17 L12 18", Brushes.Gold, 24));
            var words = new StackPanel { Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(_message);
            words.Children.Add(new TextBlock { Text = "Click anywhere to close", FontSize = 11, Foreground = Brushes.Wheat });
            Grid.SetColumn(words, 1);
            content.Children.Add(words);
            base.Child = content;
            _dismiss.Tick += (_, _) => Dismiss();

            _animation.Tick += (_, _) =>
            {
                var progress = Math.Min(1, (DateTime.UtcNow - _started).TotalMilliseconds / 180);
                var remaining = progress - 1;
                var eased = 1 + 2.70158 * remaining * remaining * remaining + 1.70158 * remaining * remaining;

                _scale.ScaleX = _closing
                    ? 1 - 0.04 * progress
                    : Math.Min(1, 0.96 + 0.04 * eased);

                _scale.ScaleY = _closing
                    ? 1 - 0.25 * progress
                    : 0.75 + 0.25 * eased;

                base.Opacity = _closing
                    ? 1 - progress
                    : 1;

                _offset.Y = _closing
                    ? 12 * progress
                    : 12 * Math.Pow(1 - progress, 3);

                if (progress >= 1)
                {
                    _animation.Stop();

                    if (_closing)
                        Clear();
                }
            };

            base.DetachedFromVisualTree += (_, _) => Clear();
        }

        public void Show(string message)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            Clear();
            _message.Text = message;
            base.IsVisible = true;
            _closing = false;
            _offset.Y = 12;
            _scale.ScaleX = 0.96;
            _scale.ScaleY = 0.75;
            base.Opacity = 1;
            _started = DateTime.UtcNow;
            _animation.Start();
            _dismiss.Start();
        }

        public void Dismiss()
        {
            if (base.IsVisible == false)
                return;

            _dismiss.Stop();
            _closing = true;
            _started = DateTime.UtcNow;
            _animation.Start();
        }

        public void Clear()
        {
            _dismiss.Stop();
            _animation.Stop();
            base.IsVisible = false;
            _offset.Y = 0;
            _scale.ScaleX = _scale.ScaleY = 1;
            base.Opacity = 1;
            ClearedEvt?.Invoke();
        }
    }
}
