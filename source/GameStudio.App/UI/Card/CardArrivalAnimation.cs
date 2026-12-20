using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace GameStudio.App
{
    // Owns only the card's render transform; layout and collapsed dimensions stay intact.
    internal sealed class CardArrivalAnimation : IDisposable
    {
        private readonly Control _target;
        private readonly ScaleTransform _scale = new(1, 1);
        private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        private readonly Stopwatch _clock = new();
        private readonly bool _motionAllowed;
        private bool _active = true;
        private bool _pending;
        private bool _disposed;

        public bool IsRunning
            => _timer.IsEnabled;

        public CardArrivalAnimation(Control target)
        {
            ArgumentNullException.ThrowIfNull(target);
            _target = target;
            _motionAllowed = SystemParametersInfo(0x1042, 0, out var animation, 0) == false || animation != 0;
            target.RenderTransform = _scale;
            target.RenderTransformOrigin = RelativePoint.Center;
            target.AttachedToVisualTree += Attached;
            target.DetachedFromVisualTree += Detached;
            _timer.Tick += (_, _) => Tick();
        }

        public void Play()
        {
            if (_disposed)
                return;

            _pending = true;
            QueueStart();
        }

        public void SetActive(bool active)
        {
            _active = active && _disposed == false;
            if (_active)
                QueueStart();
            else
                Stop();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _pending = false;
            _target.AttachedToVisualTree -= Attached;
            _target.DetachedFromVisualTree -= Detached;
            Stop();
        }

        private void Attached(object? sender, VisualTreeAttachmentEventArgs args)
            => QueueStart();

        private void Detached(object? sender, VisualTreeAttachmentEventArgs args)
            => Stop();

        private void QueueStart()
        {
            if (_pending && _active && _disposed == false)
                Dispatcher.UIThread.Post(Start, DispatcherPriority.Loaded);
        }

        private void Start()
        {
            if (_disposed || _pending == false || _active == false || _target.IsEffectivelyVisible == false
                || _target.GetVisualRoot() == null || _target.Bounds.Width <= 0 || _target.Bounds.Height <= 0)
                return;

            _pending = false;
            if (_motionAllowed == false)
                return;

            _clock.Restart();
            Paint(0);
            _timer.Start();
        }

        private void Tick()
        {
            if (_target.IsEffectivelyVisible == false || _active == false)
            {
                Stop();

                return;
            }

            var progress = Math.Clamp(_clock.Elapsed.TotalMilliseconds / 260, 0, 1);
            Paint(progress);
            if (progress >= 1)
                Stop();
        }

        private void Paint(double progress)
        {
            var rise = Math.Min(1, progress / 0.45);
            var settle = Math.Clamp((progress - 0.45) / 0.55, 0, 1);

            var delta = progress < 0.45
                ? -0.03 + 0.055 * (1 - Math.Pow(1 - rise, 3))
                : 0.025 * (1 - settle * settle * (3 - 2 * settle));

            _scale.ScaleX = 1 + Math.Clamp(delta, -6 / Math.Max(1, _target.Bounds.Width), 6 / Math.Max(1, _target.Bounds.Width));
            _scale.ScaleY = 1 + Math.Clamp(delta, -6 / Math.Max(1, _target.Bounds.Height), 6 / Math.Max(1, _target.Bounds.Height));
            _target.Opacity = 0.9 + 0.1 * Math.Min(1, progress * 4);
        }

        private void Stop()
        {
            _timer.Stop();
            _scale.ScaleX = _scale.ScaleY = 1;
            _target.Opacity = 1;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);
    }
}
