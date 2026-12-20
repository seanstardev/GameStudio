using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;

namespace GameStudio.App
{
    internal sealed class OverlaySpinnerView : Control
    {
        private CompositionCustomVisual? _visual;
        private OverlaySpinnerHandler? _handler;

        public OverlaySpinnerView()
        {
            base.Width = base.Height = 52;
            AutomationProperties.SetName(this, "Loading");
            base.AttachedToVisualTree += OnAttached;
            base.DetachedFromVisualTree += OnDetached;
            base.SizeChanged += (_, _) => UpdateSize();
        }

        private void OnAttached(object? sender, VisualTreeAttachmentEventArgs args)
        {
            var element = ElementComposition.GetElementVisual(this);
            if (element == null)
                return;
            _handler = new OverlaySpinnerHandler();
            _visual = element.Compositor.CreateCustomVisual(_handler);
            ElementComposition.SetElementChildVisual(this, _visual);
            UpdateSize();
            _visual.SendHandlerMessage(true);
        }

        private void OnDetached(object? sender, VisualTreeAttachmentEventArgs args)
        {
            _visual?.SendHandlerMessage(false);
            ElementComposition.SetElementChildVisual(this, null);
            _visual = null;
            _handler = null;
        }

        private void UpdateSize()
        {
            if (_visual != null)
                _visual.Size = new Vector(base.Bounds.Width, base.Bounds.Height);
        }
    }
}
