using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameStudio.App
{
    internal sealed class GamePreviewRecoveryView : Grid
    {
        private readonly Border _halo;
        private readonly ScaleTransform _scale = new(1, 1);
        private readonly DispatcherTimer _pulse = new() { Interval = TimeSpan.FromMilliseconds(33) };
        private readonly Stopwatch _clock = new();
        private GamePreviewRecoveryEnum _state;
        private bool _active = true;
        private bool _motionAllowed;

        public Button Action { get; }

        public GamePreviewRecoveryView(string id)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            _motionAllowed = SystemParametersInfo(0x1042, 0, out var animation, 0) == false || animation != 0;
            base.Width = 28;
            base.Height = 30;
            base.IsVisible = false;
            var amber = StudioTheme.Brush(StudioAttentionStyle.FaultOutline);

            _halo = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = amber,
                Opacity = 0.14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false, RenderTransform = _scale, RenderTransformOrigin = RelativePoint.Center,
                BoxShadow = new BoxShadows(new BoxShadow { Color = Color.Parse("#90F2C66D"), Blur = 4 })
            };

            base.Children.Add(_halo);
            Action = StudioTabHeaderView.ActionButton(StudioIcons.Stop, "Stop unresponsive preview", "GamePreview-" + id, amber);
            base.Children.Add(Action);
            _pulse.Tick += (_, _) => PaintPulse();
            base.DetachedFromVisualTree += (_, _) => StopPulse();
            base.AttachedToVisualTree += (_, _) => UpdatePulse();
        }

        public void Present(GamePreviewRecoveryEnum state, bool enabled, string status)
        {
            ArgumentNullException.ThrowIfNull(status);
            var retry = state is GamePreviewRecoveryEnum.Failed or GamePreviewRecoveryEnum.Stopped;
            if (_state != state)
            {
                Action.Content = StudioIcons.Create(retry
                    ? StudioIcons.Refresh
                    : StudioIcons.Stop, StudioTheme.Brush(StudioAttentionStyle.FaultOutline), 15);

                _state = state;
            }
            base.IsVisible = state != GamePreviewRecoveryEnum.None;
            Action.IsEnabled = enabled && state != GamePreviewRecoveryEnum.Stopping;
            _halo.IsVisible = state == GamePreviewRecoveryEnum.Unresponsive;

            var title = retry
                ? "Retry preview"
                : state == GamePreviewRecoveryEnum.Stopping
                    ? "Finishing accepted saves before stopping"
                    : "Stop unresponsive preview";

            AutomationProperties.SetName(Action, title);
            ToolTip.SetTip(Action, title + ". " + status);
            UpdatePulse();
        }

        public void SetActive(bool active)
        {
            _active = active;
            UpdatePulse();
        }

        private void UpdatePulse()
        {
            if (_state == GamePreviewRecoveryEnum.Unresponsive && _active && _motionAllowed && base.IsEffectivelyVisible)
            {
                if (_pulse.IsEnabled == false)
                {
                    _clock.Restart();
                    _pulse.Start();
                }
            }
            else
                StopPulse();
        }

        private void PaintPulse()
        {
            if (_active == false || base.IsEffectivelyVisible == false)
            {
                StopPulse();

                return;
            }

            var wave = (1 - Math.Cos(_clock.Elapsed.TotalMilliseconds * Math.PI * 2 / 1500)) / 2;
            _halo.Opacity = 0.12 + wave * 0.24;
            _scale.ScaleX = _scale.ScaleY = 0.92 + wave * 0.12;
        }

        private void StopPulse()
        {
            _pulse.Stop();
            _halo.Opacity = 0.14;
            _scale.ScaleX = _scale.ScaleY = 1;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);
    }
}
