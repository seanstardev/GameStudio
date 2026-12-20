using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace GameStudio.App
{
    internal sealed class StudioTabStripView : Grid
    {
        public ThinScrollView Scroller { get; }

        public StudioTabStripView(StackPanel headings)
        {
            ArgumentNullException.ThrowIfNull(headings);
            var baseline = new Grid();
            baseline.Children.Add(new Border
            {
                BorderBrush = StudioTheme.Brush("#4AA5CE"), BorderThickness = new Thickness(0, 0, 0, 1)
            });
            baseline.Children.Add(headings);
            Scroller = new ThinScrollView(baseline);
            base.Children.Add(Scroller);

            var sides = new Border
            {
                BorderBrush = StudioTheme.Brush("#4AA5CE"), BorderThickness = new Thickness(1, 0, 1, 0),
                Height = 10, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, IsVisible = false
            };

            base.Children.Add(sides);
            Scroller.Rail.Margin = new Thickness(1, 4, 1, 0);

            Scroller.Rail.PropertyChanged += (_, args) =>
            {
                if (args.Property == IsVisibleProperty)
                    sides.IsVisible = Scroller.Rail.IsVisible;
            };
        }
    }
}
