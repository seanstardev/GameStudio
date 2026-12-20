using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    internal sealed class CollapsedCardStatusView : StackPanel
    {
        public CollapsedCardStatusView(string icon, string caption, IBrush brush)
        {
            ArgumentNullException.ThrowIfNull(icon);
            ArgumentNullException.ThrowIfNull(caption);
            ArgumentNullException.ThrowIfNull(brush);
            base.Spacing = 7;
            base.VerticalAlignment = VerticalAlignment.Top;
            base.HorizontalAlignment = HorizontalAlignment.Center;
            base.Margin = new Thickness(0, 8, 0, 0);
            base.Children.Add(StudioIcons.Create(icon, brush, 14));
            base.Children.Add(new StudioCaptionView
            {
                Text = caption, Foreground = brush, FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center
            });
        }
    }
}
