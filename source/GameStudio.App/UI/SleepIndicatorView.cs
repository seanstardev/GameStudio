using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameStudio.App
{
    internal sealed class SleepIndicatorView : Canvas
    {
        private readonly TranslateTransform _smallRise = new();
        private readonly TranslateTransform _largeRise = new();
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly Stopwatch _clock = new();
        private bool _active;

        public SleepIndicatorView()
        {
            base.Width = 24;
            base.Height = 18;
            base.IsVisible = false;
            base.IsHitTestVisible = false;
            var small = new TextBlock { Text = "Z", FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Brushes.LightSteelBlue, RenderTransform = _smallRise };
            var large = new TextBlock { Text = "Z", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Brushes.LightSteelBlue, RenderTransform = _largeRise };
            Canvas.SetLeft(small, 2);
            Canvas.SetTop(small, 6);
            Canvas.SetLeft(large, 11);
            Canvas.SetTop(large, 1);
            base.Children.Add(small);
            base.Children.Add(large);
            Avalonia.Automation.AutomationProperties.SetName(this, "Sleeping: tokens exhausted");

            _timer.Tick += (_, _) =>
            {
                var phase = _clock.Elapsed.TotalSeconds * Math.PI;
                _smallRise.Y = Math.Sin(phase) * 1.5;
                _largeRise.Y = Math.Sin(phase - 0.9) * 1.5;
            };

            base.DetachedFromVisualTree += (_, _) => Stop();

            base.AttachedToVisualTree += (_, _) =>
            {
                if (_active)
                    Start();
            };
        }

        public void SetActive(bool active)
        {
            if (_active == active)
                return;
            _active = active;
            base.IsVisible = active;
            if (active && TopLevel.GetTopLevel(this) != null)
                Start();
            else
                Stop();
        }

        private void Start()
        {
            _clock.Restart();
            _timer.Start();
        }

        private void Stop()
        {
            _clock.Reset();
            _timer.Stop();
            _smallRise.Y = _largeRise.Y = 0;
        }
    }
}
