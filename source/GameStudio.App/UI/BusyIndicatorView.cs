using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameStudio.App
{
    internal sealed class BusyIndicatorView : Grid
    {
        internal const string Accent = "#47D5FA";
        internal const double PeriodSeconds = 0.99;
        private readonly RotateTransform _rotation = new();
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(PeriodSeconds / 30) };
        private bool _active;

        public BusyIndicatorView()
            : this(Brush.Parse(Accent))
        {
        }

        public BusyIndicatorView(IBrush brush)
            : this(brush, 14)
        {
        }

        public BusyIndicatorView(IBrush brush, double size)
        {
            ArgumentNullException.ThrowIfNull(brush);
            base.Width = base.Height = size;
            base.IsVisible = false;
            var arc = StudioIcons.Create("M12 3 A9 9 0 1 1 3 12", brush, size);
            arc.RenderTransform = _rotation;
            arc.RenderTransformOrigin = RelativePoint.Center;
            base.Children.Add(arc);
            _timer.Tick += (_, _) => _rotation.Angle = (_rotation.Angle + 12) % 360;
            base.DetachedFromVisualTree += (_, _) => _timer.Stop();

            base.AttachedToVisualTree += (_, _) =>
            {
                if (_active)
                    _timer.Start();
            };
        }

        public void SetActive(bool active)
        {
            if (_active == active)
                return;

            _active = active;
            base.IsVisible = active;
            if (active)
                _timer.Start();
            else
                _timer.Stop();
        }
    }
}
