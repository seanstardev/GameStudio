using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace GameStudio.App
{
    // The operation owns the target. Only its foreground window may display progress.
    /// <summary>Keeps operation progress attached to its target only while the owning window is active.</summary>
    internal abstract class ProgressPopupBase : Popup
    {
        private Window? _owner;
        private Control? _target;

        protected ProgressPopupBase()
        {
            base.IsLightDismissEnabled = false;
            base.IsHitTestVisible = false;
            base.TakesFocusFromNativeControl = false;
        }

        public void Show(Control target)
        {
            ArgumentNullException.ThrowIfNull(target);
            if (ReferenceEquals(target, _target) == false)
            {
                Hide();
                if (TopLevel.GetTopLevel(target) is not Window window)
                    return;

                _target = target;
                _owner = window;
                target.DetachedFromVisualTree += Detached;
                window.PropertyChanged += OwnerChanged;
                window.Closed += ClosedWindow;
            }
            Refresh();
        }

        public void Hide()
        {
            if (_owner != null)
            {
                _owner.PropertyChanged -= OwnerChanged;
                _owner.Closed -= ClosedWindow;
                _owner = null;
            }
            if (_target != null)
            {
                _target.DetachedFromVisualTree -= Detached;
                _target = null;
            }
            base.IsOpen = false;
            base.PlacementTarget = null;
        }

        private void OwnerChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.Property == WindowBase.IsActiveProperty || args.Property == Window.WindowStateProperty || args.Property == IsVisibleProperty)
                Refresh();
        }

        private void Detached(object? sender, VisualTreeAttachmentEventArgs args)
            => Hide();

        private void ClosedWindow(object? sender, EventArgs args)
            => Hide();

        private void Refresh()
        {
            if (_owner is { IsActive: true, IsVisible: true, WindowState: not WindowState.Minimized }
                && _target is { IsEffectivelyVisible: true })
            {
                base.PlacementTarget = _target;
                base.IsOpen = true;
            }
            else
                base.IsOpen = false;
        }
    }
}
