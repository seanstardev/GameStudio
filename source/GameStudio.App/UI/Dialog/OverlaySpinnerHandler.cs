using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Rendering.Composition;

namespace GameStudio.App
{
    internal sealed class OverlaySpinnerHandler : CompositionCustomVisualHandler
    {
        // Match the 25-unit StudioIcons canvas. Dash lengths are multiples of the stroke width.
        private const double Radius = 9;
        private const double Stroke = 1.8;
        private const double Quarter = Math.PI * Radius / (2 * Stroke);

        private static readonly ImmutablePen Arc = new(
            new ImmutableSolidColorBrush(Color.Parse(BusyIndicatorView.Accent)), Stroke,
            new ImmutableDashStyle(new[] { Quarter * 3, Quarter }, 0), PenLineCap.Round);

        private bool _active;
        private double _rotation;

        public override void OnMessage(object message)
        {
            if (message is not bool active)
                return;
            _active = active;
            Invalidate();
            if (active)
                RegisterForNextAnimationFrameUpdate();
        }

        public override void OnAnimationFrameUpdate()
        {
            if (_active == false)
                return;
            Invalidate();
            RegisterForNextAnimationFrameUpdate();
        }

        public override void OnRender(ImmediateDrawingContext context)
        {
            if (_active == false)
                return;
            _rotation = CompositionNow.TotalSeconds * Math.PI * 2 / BusyIndicatorView.PeriodSeconds;
            var scale = Math.Min(EffectiveSize.X, EffectiveSize.Y) / 25;
            if (scale <= 0)
                return;

            var transform = Matrix.CreateScale(scale, scale)
                * Matrix.CreateRotation(_rotation - Math.PI / 2)
                * Matrix.CreateTranslation(EffectiveSize.X / 2, EffectiveSize.Y / 2);

            using (context.PushPreTransform(transform))
                context.DrawEllipse(null, Arc, default, Radius, Radius);
        }
    }
}
