using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Diagnostics;
using Avalonia.Controls.Primitives;

namespace GameStudio.App
{
    internal sealed class ToolTipInputBehavior : AvaloniaObject
    {
        public static readonly AttachedProperty<bool> EnabledProperty =
            AvaloniaProperty.RegisterAttached<ToolTipInputBehavior, ToolTip, bool>("Enabled");

        static ToolTipInputBehavior()
        {
            EnabledProperty.Changed.AddClassHandler<ToolTip>((tip, change) =>
            {
                var provider = (IPopupHostProvider)tip;
                if (change.GetNewValue<bool>())
                {
                    provider.PopupHostChanged += IgnorePointer;
                    IgnorePointer(provider.PopupHost);
                }
                else
                    provider.PopupHostChanged -= IgnorePointer;
            });
        }

        private ToolTipInputBehavior()
        {
        }

        private static void IgnorePointer(IPopupHost? host)
        {
            if (host != null)
                host.IsHitTestVisible = false;
        }
    }
}
