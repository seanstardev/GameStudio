using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    internal sealed class StartingPointBadgeView : Border
    {
        public StudioCaptionView Caption { get; }

        public StartingPointBadgeView()
        {
            var colour = StudioTheme.Brush("#DFB7F5");
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(StudioIcons.Create(StudioIcons.Lock, colour, 12));

            Caption = new StudioCaptionView
            {
                Text = "Starting point", FontSize = 11, LineHeight = 14, Foreground = colour,
                VerticalAlignment = VerticalAlignment.Center
            };

            label.Children.Add(Caption);
            base.Child = label;
            base.Background = StudioTheme.Brush("#2C233A");
            base.BorderBrush = StudioTheme.Brush("#745382");
            base.BorderThickness = new Thickness(1);
            base.CornerRadius = new CornerRadius(5);
            base.Padding = new Thickness(6, 3);
            base.HorizontalAlignment = HorizontalAlignment.Left;
            base.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(this, "Kept with this game as its original starting point. It cannot be deleted.");
        }
    }
}
