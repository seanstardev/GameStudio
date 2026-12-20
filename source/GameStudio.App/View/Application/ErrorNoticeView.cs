using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameStudio.App
{
    internal sealed class ErrorNoticeView : Border
    {
        private readonly StudioCaptionView _message = new()
        {
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };

        private readonly DispatcherTimer _clear = new() { Interval = TimeSpan.FromSeconds(7) };
        private readonly DispatcherTimer _animation = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        private readonly TranslateTransform _offset = new();
        private readonly Stopwatch _appearance = new();

        public ErrorNoticeView()
        {
            base.IsVisible = false;
            base.Background = StudioTheme.Brush("#3C1D28");
            base.BorderBrush = StudioTheme.Brush("#8B455B");
            base.BorderThickness = new Thickness(0, 1, 0, 1);
            base.Padding = new Thickness(12, 7);
            base.RenderTransform = _offset;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            row.Children.Add(_message);
            var close = StudioIcons.CloseButton(Brushes.LightSteelBlue, 24, 12);
            close.CornerRadius = new CornerRadius(6);
            ToolTip.SetTip(close, "Dismiss error");
            close.Click += (_, _) => Clear();
            Grid.SetColumn(close, 1);
            row.Children.Add(close);
            base.Child = row;
            _clear.Tick += (_, _) => Clear();
            _animation.Tick += (_, _) => Animate();
            base.DetachedFromVisualTree += (_, _) => Clear();
        }

        public void Show(string message)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            _clear.Stop();
            _message.Text = message;
            ToolTip.SetTip(_message, message);
            base.Opacity = 0;
            _offset.Y = -8;
            base.IsVisible = true;
            _appearance.Restart();
            _animation.Start();
            _clear.Start();
        }

        public void ClearIfShowing(string message)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            if (_message.Text == message)
                Clear();
        }

        public void Clear()
        {
            _clear.Stop();
            _animation.Stop();
            _appearance.Reset();
            base.IsVisible = false;
        }

        private void Animate()
        {
            var progress = Math.Clamp(_appearance.Elapsed.TotalMilliseconds / 180, 0, 1);
            base.Opacity = 1 - Math.Pow(1 - progress, 3);
            _offset.Y = -8 * Math.Pow(1 - progress, 3);
            if (progress >= 1)
                _animation.Stop();
        }
    }
}
